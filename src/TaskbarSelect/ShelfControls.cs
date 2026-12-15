using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal static class ShelfAppearance
    {
        internal static bool TransparencyValue(object value) { return value == null || (value is int && (int)value == 1); }
        internal static bool TransparencyEnabled()
        {
            try {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return TransparencyValue(key == null ? null : key.GetValue("EnableTransparency"));
            } catch (System.Security.SecurityException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.IO.IOException) { return false; }
        }
        internal static bool GhostAllowed(bool highContrast, bool transparency, bool opaque, bool failed)
        { return !highContrast && transparency && !opaque && !failed; }
    }

    internal sealed class ShelfMotion
    {
        internal const int RevealMilliseconds = 150, DismissMilliseconds = 100, RisePixels = 5;
        double from = 1, target = 1;
        long started;
        int duration;
        internal bool Active { get; private set; }
        internal bool Dismissing { get { return target == 0; } }
        internal static bool Allowed(bool clientAnimation, bool ghost, bool highContrast)
        { return clientAnimation && ghost && !highContrast; }
        internal void Reset(bool visible) { from = target = visible ? 1 : 0; Active = false; }
        internal double Value(long now)
        {
            if (!Active) return target;
            double progress = Math.Max(0, Math.Min(1, (now - started) / (double)duration));
            if (progress >= 1) Active = false;
            double remaining = 1 - progress;
            return from + (target - from) * (1 - remaining * remaining * remaining);
        }
        internal void Begin(bool visible, long now, bool animate)
        {
            double next = visible ? 1 : 0;
            if (target == next) return;
            from = Value(now); target = next; started = now;
            duration = (int)Math.Ceiling((visible ? RevealMilliseconds : DismissMilliseconds) * Math.Abs(target - from));
            Active = animate && duration > 0;
        }
    }

    internal static class ShelfPaint
    {
        [StructLayout(LayoutKind.Sequential)] struct BitmapInfo
        {
            internal uint Size; internal int Width, Height; internal ushort Planes, Bits;
            internal uint Compression, ImageSize; internal int X, Y; internal uint Colors, Important;
        }
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr value);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sx, int sy, uint operation);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr value);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { internal byte Operation, Flags, Alpha, Format; }
        [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point destination,
            ref Size size, IntPtr source, ref Point origin, uint key, ref Blend blend, uint flags);
        internal static Color Surface(bool highContrast) { return highContrast ? SystemColors.Window : Ui.Surface; }
        internal static Color Ink(bool highContrast) { return highContrast ? SystemColors.WindowText : Ui.Text; }
        internal static Color Border(bool highContrast) { return highContrast ? SystemColors.WindowText : Ui.Dark ? Color.FromArgb(94, 101, 108) : Color.FromArgb(183, 190, 196); }
        internal static bool ValidSelection(IntPtr value) { return value != IntPtr.Zero && value != new IntPtr(-1); }
        internal static Rectangle BadgeBounds(Size size, int dpi, int count)
        {
            int width = WindowShelfPolicy.Scale(count < 10 ? 14 : count < 100 ? 20 : 26, dpi), height = WindowShelfPolicy.Scale(15, dpi);
            return new Rectangle(size.Width - WindowShelfPolicy.Scale(1, dpi) - width, size.Height - height, width, height);
        }
        internal static Bitmap Canvas(Size size, int dpi)
        {
            var bitmap = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height), PixelFormat.Format32bppPArgb);
            bitmap.SetResolution(dpi, dpi); return bitmap;
        }
        // One curve and one scanline for all icons in a reveal/dismiss frame.
        internal sealed class ButtonFade
        {
            readonly double visibility;
            readonly byte[] fade;
            byte[] row;
            internal ButtonFade(double visibility)
            {
                this.visibility = Math.Max(0, Math.Min(1, visibility));
                if (this.visibility == 1) return;
                fade = new byte[256];
                for (int i = 0; i < fade.Length; i++) fade[i] = (byte)Math.Round(i * this.visibility);
            }
            internal void Apply(Bitmap bitmap, int rise)
            {
                if (fade == null) return;
                int offset = (int)Math.Round(Math.Max(0, rise) * (1 - visibility)), width = bitmap.Width * 4;
                if (row == null || row.Length < width) row = new byte[width];
                var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
                try {
                    // Read from above and write bottom-up. No future source row
                    // is overwritten, including frames with zero translation.
                    for (int y = bitmap.Height - 1; y >= 0; y--) {
                        if (y >= offset) {
                            Marshal.Copy(IntPtr.Add(data.Scan0, (y - offset) * data.Stride), row, 0, width);
                            for (int i = 0; i < width; i++) row[i] = fade[row[i]];
                        } else Array.Clear(row, 0, width);
                        // Alpha one keeps the whole stationary button clickable
                        // even before the first visible pixels of the reveal.
                        for (int i = 3; i < width; i += 4) if (row[i] == 0) row[i] = 1;
                        Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * data.Stride), width);
                    }
                } finally { bitmap.UnlockBits(data); }
            }
        }
        internal static GraphicsPath Round(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath(); float diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90); path.CloseFigure(); return path;
        }
        internal static void Text(Graphics graphics, string text, Font font, Rectangle bounds, Color color, bool center)
        {
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat { Alignment = center ? StringAlignment.Center : StringAlignment.Near,
                LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                graphics.DrawString(text, font, brush, bounds, format);
        }
        static void Pool(Graphics graphics, RectangleF bounds, Color color)
        {
            using (var path = new GraphicsPath()) {
                path.AddEllipse(bounds);
                using (var brush = new PathGradientBrush(path) { CenterColor = color, SurroundColors = new[] { Color.FromArgb(0, color) } }) graphics.FillPath(brush, path);
            }
        }
        internal static void Ground(Graphics graphics, Size size, int dpi, bool hover, bool down)
        {
            float scale = dpi / 96f, x = size.Width / 2f, y = size.Height - 5 * scale;
            Pool(graphics, new RectangleF(x - 11 * scale, y - scale, 22 * scale, 5 * scale), Color.FromArgb(hover ? 23 : 17, 0, 0, 0));
            if (hover || down) {
                Pool(graphics, new RectangleF(x - 13 * scale, y - 2 * scale, 26 * scale, 5 * scale), Color.FromArgb(down ? 30 : 21, 162, 226, 207));
                using (var faint = new Pen(Color.FromArgb(19, 182, 228, 212), .55f * scale)) graphics.DrawEllipse(faint, x - 15 * scale, y - 2.5f * scale, 30 * scale, 6 * scale);
                using (var ripple = new Pen(Color.FromArgb(down ? 116 : 94, 179, 233, 215), .7f * scale)) graphics.DrawEllipse(ripple, x - 11 * scale, y - 1.5f * scale, 22 * scale, 4 * scale);
            } else using (var crescent = new Pen(Color.FromArgb(83, 219, 227, 223), .6f * scale))
                graphics.DrawArc(crescent, x - 6 * scale, y - scale, 12 * scale, 2.5f * scale, 20, 140);
        }
        internal static bool WithPixels(Bitmap bitmap, Func<IntPtr, bool> draw)
        {
            // A top-down premultiplied DIB is shared by layered presentation and opaque fallback.
            var info = new BitmapInfo { Size = 40, Width = bitmap.Width, Height = -bitmap.Height, Planes = 1, Bits = 32 };
            IntPtr bits, dc = CreateCompatibleDC(IntPtr.Zero), dib = CreateDIBSection(IntPtr.Zero, ref info, 0, out bits, IntPtr.Zero, 0);
            IntPtr previous = IntPtr.Zero;
            try {
                if (dc == IntPtr.Zero || dib == IntPtr.Zero || bits == IntPtr.Zero) return false;
                var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try {
                    var row = new byte[bitmap.Width * 4];
                    for (int y = 0; y < bitmap.Height; y++) {
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                        Marshal.Copy(row, 0, IntPtr.Add(bits, y * row.Length), row.Length);
                    }
                } finally { bitmap.UnlockBits(data); }
                previous = SelectObject(dc, dib);
                if (!ValidSelection(previous)) { previous = IntPtr.Zero; return false; }
                return draw(dc);
            } finally {
                if (previous != IntPtr.Zero && dc != IntPtr.Zero) SelectObject(dc, previous);
                if (dib != IntPtr.Zero) DeleteObject(dib); if (dc != IntPtr.Zero) DeleteDC(dc);
            }
        }
        internal static bool Present(Graphics graphics, Bitmap bitmap, Point location)
        {
            return WithPixels(bitmap, delegate(IntPtr source) {
                IntPtr target = graphics.GetHdc();
                try { return BitBlt(target, location.X, location.Y, bitmap.Width, bitmap.Height, source, 0, 0, 0x00CC0020); }
                finally { graphics.ReleaseHdc(target); }
            });
        }
        internal static bool PresentLayered(IntPtr window, Bitmap bitmap, Point location)
        {
            return WithPixels(bitmap, delegate(IntPtr source) {
                var origin = Point.Empty; var size = bitmap.Size; var blend = new Blend { Alpha = 255, Format = 1 };
                return UpdateLayeredWindow(window, IntPtr.Zero, ref location, ref size, source, ref origin, 0, ref blend, 2);
            });
        }
    }

    internal sealed class ShelfPopup : Form
    {
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        readonly Font popupFont = new Font("Segoe UI", 9);
        readonly bool opaque;
        readonly ShelfMotion motion = new ShelfMotion();
        readonly Stopwatch motionClock = Stopwatch.StartNew();
        readonly Timer motionTimer = new Timer { Interval = 15 };
        Action dismissed;
        Func<bool> reentered;
        int frameGeneration;
        bool clientAnimation;
        bool failed, transparency = true, scheduled, rendering;
        internal bool UsesLayeredSurface { get { return !opaque && !failed; } }
        internal bool GhostEnabled { get { return ShelfAppearance.GhostAllowed(HighContrast, transparency, opaque, failed); } }
        internal string MaterialKind { get { return GhostEnabled ? "Ghost" : "Opaque"; } }
        internal bool HighContrast { get; private set; }
        internal bool AnimationEnabled { get { return ShelfMotion.Allowed(clientAnimation, GhostEnabled, HighContrast); } }
        internal bool AnimationRunning { get { return motionTimer.Enabled; } }
        internal bool IsDismissing { get { return motion.Dismissing; } }
        internal double RevealProgress { get { return motion.Value(motionClock.ElapsedMilliseconds); } }
        internal string EmptyText = "";
        internal int EmptyTextInsetRight;
        internal ShelfPopup(string name) : this(name, false) { }
        internal ShelfPopup(string name, bool opaque)
        {
            this.opaque = opaque;
            Text = name; AccessibleName = name; FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None; BackColor = Ui.Surface; ForeColor = Ui.Text;
            Font = popupFont; DoubleBuffered = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
            SetStyle(ControlStyles.Selectable, false);
            motionTimer.Tick += delegate { AnimateFrame(); };
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ApplyMaterial(); }
        protected override void OnHandleDestroyed(EventArgs e) { StopMotion(); base.OnHandleDestroyed(e); }
        void ApplyMaterial()
        {
            HighContrast = SystemInformation.HighContrast;
            transparency = ShelfAppearance.TransparencyEnabled();
            int enabled;
            clientAnimation = SystemParametersInfo(0x1042, 0, out enabled, 0) && enabled != 0;
            BackColor = ShelfPaint.Surface(HighContrast); ForeColor = ShelfPaint.Ink(HighContrast);
            foreach (var list in Controls.OfType<ListBox>()) { list.BackColor = BackColor; list.ForeColor = ForeColor; }
            if (!AnimationEnabled) {
                if (motion.Dismissing) { FinishDismiss(); return; }
                StopMotion();
            }
            Invalidate(true);
            ScheduleFrame();
        }
        void UseOpaqueFallback()
        {
            if (failed) return;
            bool leaving = motion.Dismissing; Action complete = dismissed;
            failed = true; UpdateStyles(); Invalidate(true);
            StopMotion();
            if (leaving) { Hide(); if (complete != null) complete(); }
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        { get { var p = base.CreateParams; p.ExStyle |= 0x8 | 0x80 | 0x08000000; if (UsesLayeredSurface) p.ExStyle |= 0x80000; return p; } }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021) { m.Result = new IntPtr(3); return; }
            base.WndProc(ref m);
            if (IsHandleCreated && (m.Msg == 0x001A || m.Msg == 0x031A || m.Msg == 0x031E)) ApplyMaterial();
        }
        protected override void OnShown(EventArgs e) { base.OnShown(e); PaintLayer(); }
        void PrepareReveal()
        {
            if (!IsHandleCreated) CreateHandle();
            motion.Reset(false); motion.Begin(true, motionClock.ElapsedMilliseconds, AnimationEnabled);
            PaintLayer(AnimationEnabled ? 0 : 1);
        }
        protected override void SetVisibleCore(bool value)
        {
            // Prime the layered surface before WS_VISIBLE, avoiding an opaque first frame.
            if (value && !Visible) PrepareReveal();
            else if (!value) StopMotion();
            base.SetVisibleCore(value);
            if (value && Visible && IsHandleCreated) {
                // Managed TopMost makes WinForms focus the form while showing
                // it. Stack the strip through Win32 without taking focus.
                SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x200);
                if (motion.Active) motionTimer.Start();
            }
        }
        internal void DismissAnimated(Action complete, Func<bool> returned)
        {
            if (IsDisposed || Disposing || dismissed != null) return;
            dismissed = complete; reentered = returned;
            motion.Begin(false, motionClock.ElapsedMilliseconds, AnimationEnabled && Visible);
            if (motion.Active) motionTimer.Start(); else FinishDismiss();
        }
        internal void CancelDismiss()
        {
            if (!motion.Dismissing || IsDisposed || Disposing) return;
            dismissed = null; reentered = null;
            motion.Begin(true, motionClock.ElapsedMilliseconds, AnimationEnabled && Visible);
            if (motion.Active) motionTimer.Start(); else motionTimer.Stop();
            ScheduleFrame();
        }
        void FinishDismiss()
        {
            Action complete = dismissed;
            StopMotion(); Hide();
            if (complete != null) complete();
        }
        void StopMotion()
        {
            motionTimer.Stop(); motion.Reset(true); dismissed = null; reentered = null;
            frameGeneration++; scheduled = false;
        }
        void AnimateFrame()
        {
            if (!Visible || IsDisposed || Disposing || !IsHandleCreated) { StopMotion(); return; }
            if (motion.Dismissing && reentered != null && reentered()) CancelDismiss();
            PaintLayer();
            if (IsDisposed || Disposing) return;
            if (!motion.Active) {
                motionTimer.Stop();
                if (motion.Dismissing) FinishDismiss();
            }
        }
        protected override void OnInvalidated(InvalidateEventArgs e) { base.OnInvalidated(e); ScheduleFrame(); }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); ScheduleFrame(); }
        protected override void OnControlAdded(ControlEventArgs e) { base.OnControlAdded(e); ScheduleFrame(); }
        protected override void OnControlRemoved(ControlEventArgs e) { base.OnControlRemoved(e); ScheduleFrame(); }
        internal void ScheduleFrame()
        {
            if (!UsesLayeredSurface || !Visible || scheduled || rendering || !IsHandleCreated || IsDisposed || Disposing) return;
            scheduled = true; int expected = frameGeneration;
            BeginInvoke((Action)delegate {
                if (expected != frameGeneration) return;
                scheduled = false;
                if (!IsDisposed && !Disposing && IsHandleCreated && Visible) PaintLayer();
            });
        }
        void PaintLayer()
        { PaintLayer(RevealProgress); }
        void PaintLayer(double visibility)
        {
            if (!UsesLayeredSurface || rendering || !IsHandleCreated || ClientSize.Width < 1 || ClientSize.Height < 1) return;
            rendering = true;
            try { using (var bitmap = Render(GhostEnabled, HighContrast, visibility)) if (!ShelfPaint.PresentLayered(Handle, bitmap, Location)) UseOpaqueFallback(); }
            finally { rendering = false; }
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        internal Bitmap Render(bool ghost, bool highContrast)
        { return Render(ghost, highContrast, 1); }
        internal Bitmap Render(bool ghost, bool highContrast, double visibility)
        {
            visibility = ghost && !highContrast ? Math.Max(0, Math.Min(1, visibility)) : 1;
            var bitmap = ShelfPaint.Canvas(ClientSize, DeviceDpi);
            using (var graphics = Graphics.FromImage(bitmap)) {
                graphics.Clear(ghost ? Color.Transparent : ShelfPaint.Surface(highContrast)); graphics.SmoothingMode = SmoothingMode.AntiAlias;
                if (!ghost) using (var path = ShelfPaint.Round(new RectangleF(.5f, .5f, bitmap.Width - 1, bitmap.Height - 1), WindowShelfPolicy.Scale(4, DeviceDpi)))
                using (var pen = new Pen(ShelfPaint.Border(highContrast))) graphics.DrawPath(pen, path);
                var textBounds = ClientRectangle; textBounds.Width = Math.Max(0, textBounds.Width - EmptyTextInsetRight);
                textBounds.Offset(0, (int)Math.Round(WindowShelfPolicy.Scale(ShelfMotion.RisePixels, DeviceDpi) * (1 - visibility)));
                ShelfPaint.Text(graphics, EmptyText, Font, textBounds, Color.FromArgb((int)Math.Round(255 * visibility), ShelfPaint.Ink(highContrast)), true);
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.InterpolationMode = InterpolationMode.NearestNeighbor; graphics.PixelOffsetMode = PixelOffsetMode.Half;
                var fade = visibility == 1 ? null : new ShelfPaint.ButtonFade(visibility);
                foreach (var button in Controls.OfType<ShelfButton>())
                    using (var icon = button.RenderCurrent(ghost, highContrast)) {
                        if (fade != null) fade.Apply(icon, WindowShelfPolicy.Scale(ShelfMotion.RisePixels, (int)icon.HorizontalResolution));
                        graphics.DrawImage(icon, button.Bounds, 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel);
                    }
            }
            return bitmap;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (UsesLayeredSurface) { ScheduleFrame(); return; }
            using (var bitmap = Render(false, HighContrast)) {
                if (ShelfPaint.Present(e.Graphics, bitmap, Point.Empty)) return;
            }
            using (var bitmap = Render(false, HighContrast)) e.Graphics.DrawImageUnscaled(bitmap, Point.Empty);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) StopMotion();
            base.Dispose(disposing);
            if (disposing) { motionTimer.Dispose(); motionClock.Stop(); popupFont.Dispose(); }
        }
    }

    internal sealed class ShelfButton : Button
    {
        Point origin;
        Size dragThreshold;
        bool dragged, hovered, pressed;
        internal int Count;
        readonly int dpi;
        internal ShelfButton(int dpi)
        {
            this.dpi = dpi;
            Size = new Size(WindowShelfPolicy.Scale(40, dpi), WindowShelfPolicy.Scale(40, dpi)); FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            FlatAppearance.MouseOverBackColor = Ui.Background; FlatAppearance.MouseDownBackColor = Ui.Line;
            BackColor = Ui.Surface; ForeColor = Ui.Text; TabStop = false; DoubleBuffered = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
            // MA_NOACTIVATE does not prevent Control.WmMouseDown from calling Focus.
            SetStyle(ControlStyles.UserMouse, true); SetStyle(ControlStyles.Selectable, false);
        }
        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture) pressed = false; Invalidate(); base.OnMouseCaptureChanged(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            origin = e.Location; dragged = false; pressed = e.Button == MouseButtons.Left; Invalidate();
            dragThreshold = TaskbarInput.DirectDragThreshold(SystemInformation.DragSize, (uint)DeviceDpi);
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.None && WindowShelfPolicy.Dragged(origin, e.Location, dragThreshold)) dragged = true;
            base.OnMouseMove(e);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021) { m.Result = new IntPtr(3); return; }
            // Button dispatches Click before MouseUp; inspect release coordinates first.
            if (m.Msg == 0x0202 && WindowShelfPolicy.Dragged(origin,
                new Point(unchecked((short)m.LParam.ToInt64()), unchecked((short)(m.LParam.ToInt64() >> 16))), dragThreshold)) dragged = true;
            base.WndProc(ref m);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            pressed = false; Invalidate();
            if (WindowShelfPolicy.Dragged(origin, e.Location, dragThreshold)) dragged = true;
            base.OnMouseUp(e);
        }
        protected override void OnClick(EventArgs e) { if (!dragged) base.OnClick(e); }
        protected override void OnInvalidated(InvalidateEventArgs e) { base.OnInvalidated(e); var popup = Parent as ShelfPopup; if (popup != null) popup.ScheduleFrame(); }
        protected override void OnLocationChanged(EventArgs e) { base.OnLocationChanged(e); Invalidate(); }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        internal Bitmap RenderCurrent(bool ghost, bool highContrast) { return Render(ghost, highContrast, hovered, pressed); }
        internal Bitmap Render(bool ghost, bool highContrast, bool hover, bool down)
        {
            var bitmap = ShelfPaint.Canvas(ClientSize, dpi);
            using (var graphics = Graphics.FromImage(bitmap)) {
                // Layered HWNDs pass clicks through alpha-zero pixels. This imperceptible floor
                // keeps the entire existing button rectangle interactive, not just icon pixels.
                graphics.Clear(ghost ? Color.FromArgb(1, 0, 0, 0) : ShelfPaint.Surface(highContrast)); graphics.SmoothingMode = SmoothingMode.AntiAlias;
                if (ghost) ShelfPaint.Ground(graphics, ClientSize, dpi, hover, down);
                else if (hover || down) using (var path = ShelfPaint.Round(new RectangleF(1, 1, Width - 2, Height - 2), WindowShelfPolicy.Scale(4, dpi)))
                using (var brush = new SolidBrush(highContrast ? SystemColors.Highlight : Color.FromArgb(down ? 48 : 25, Ui.Dark ? Color.White : Color.Black))) graphics.FillPath(brush, path);
                if (Image != null) {
                    var state = graphics.Save();
                    graphics.InterpolationMode = InterpolationMode.NearestNeighbor; graphics.PixelOffsetMode = PixelOffsetMode.Half;
                    graphics.DrawImage(Image, new Rectangle((Width - Image.Width) / 2, (Height - Image.Height) / 2, Image.Width, Image.Height),
                        0, 0, Image.Width, Image.Height, GraphicsUnit.Pixel); graphics.Restore(state);
                }
                Color ink = highContrast && (hover || down) ? SystemColors.HighlightText : ShelfPaint.Ink(highContrast);
                if (!String.IsNullOrEmpty(Text)) ShelfPaint.Text(graphics, Text, Font, ClientRectangle, ink, true);
                if (Count > 1) {
                    var bounds = ShelfPaint.BadgeBounds(ClientSize, dpi, Count);
                    using (var path = ShelfPaint.Round(bounds, WindowShelfPolicy.Scale(4, dpi)))
                    using (var brush = new SolidBrush(ShelfPaint.Surface(highContrast))) graphics.FillPath(brush, path);
                    ShelfPaint.Text(graphics, Count > 99 ? "99+" : Count.ToString(), Font, bounds, ShelfPaint.Ink(highContrast), true);
                }
            }
            return bitmap;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var popup = Parent as ShelfPopup; bool highContrast = popup == null ? SystemInformation.HighContrast : popup.HighContrast;
            if (popup != null && popup.UsesLayeredSurface) return;
            using (var bitmap = Render(false, highContrast, hovered, pressed)) {
                if (ShelfPaint.Present(e.Graphics, bitmap, Point.Empty)) return;
            }
            using (var opaque = Render(false, highContrast, hovered, pressed)) e.Graphics.DrawImageUnscaled(opaque, Point.Empty);
        }
    }

    internal sealed class ShelfWindowList : ListBox
    {
        internal ShelfWindowList()
        {
            TabStop = false;
            SetStyle(ControlStyles.UserMouse, true); SetStyle(ControlStyles.Selectable, false);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021) { m.Result = new IntPtr(3); return; }
            base.WndProc(ref m);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            // Skip the native mouse-down focus request, retaining native item selection
            // and scrolling; the manager still validates same-row release and dragging.
            if (e.Button == MouseButtons.Left) SelectedIndex = IndexFromPoint(e.Location);
            base.OnMouseDown(e);
        }
    }
}
