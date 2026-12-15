using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace TaskbarSelect
{
    // This button owns two illustrations. It never looks up, moves or activates
    // actual windows. The frame uses the same clock and pixels as a live surface.
    internal sealed class AppearancePreview : Button
    {
        readonly Timer timer = new Timer();
        readonly Stopwatch clock = new Stopwatch();
        readonly FocusIndicatorMotion motion = new FocusIndicatorMotion(FocusIndicatorNative.AnimationsAllowed);
        readonly FocusIndicatorSurface.FlowClock flow = new FocusIndicatorSurface.FlowClock();
        FocusIndicatorLightingRenderer renderer, backRenderer;
        FocusIndicatorVisual visual;
        Bitmap desktop, pixels, backPixels;
        Rectangle backBounds;
        bool hover, comparing;
        Form owner;
        int dpi = 96;
        bool notes, contrast;
        Point? press;
        internal FocusIndicatorMode FrameStyle { get; private set; }
        internal FocusLightingMode Lighting { get; private set; }
        internal FocusFrameFinish Finish { get; private set; }
        internal string AccentPreset { get; private set; }
        internal bool AnimationRunning { get { return !IsDisposed && timer.Enabled; } }
        internal bool NotesActive { get { return notes; } }
        int D(int value) { return Ui.Pixels(value, dpi); }
        internal AppearancePreview()
        {
            TabStop = true; AutoSize = false; AccessibleName = "Switch preview window";
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; UseVisualStyleBackColor = false;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw, true);
            timer.Tick += Tick;
        }
        internal void SetPreview(FocusIndicatorMode style, FocusLightingMode light, string color, int finish = 0, bool thumbnail = false, bool compare = false)
        {
            var stroke = FocusAppearance.NormalizeFinish(finish);
            bool highContrast = SystemInformation.HighContrast;
            bool restart = style != FrameStyle || Lighting != light || contrast != highContrast || comparing != compare;
            if (!restart && AccentPreset == color && Finish == stroke && hover == thumbnail) return;
            hover = thumbnail; comparing = compare;
            if (contrast != highContrast) ClearDesktop();
            if (compare && !restart && Finish == stroke) visual = null;
            else ClearFrame(restart);
            FrameStyle = style; Lighting = light; Finish = stroke; AccentPreset = color; contrast = highContrast;
            Describe(); Invalidate();
        }
        void Describe()
        {
            AccessibleDescription = (notes ? "Notes" : "Projects") +
                (FrameStyle == FocusIndicatorMode.Off ? " in front. " : hover ? " in front with the thumbnail hover frame. " :
                    " in front with the focused frame. ") +
                (comparing && FrameStyle != FocusIndicatorMode.Off ? (hover ? "Focused frame behind. " : "Thumbnail hover frame behind. ") : "") +
                FocusAppearance.FrameLabel((int)FrameStyle) +
                ", " + FocusAppearance.FinishLabel((int)Finish) + ", " + FocusAppearance.LightingLabels[FocusAppearance.LightingIndex(Lighting)] +
                ", " + FocusAppearance.AccentLabel(AccentPreset) + ". Press Space to switch windows.";
        }
        internal Rectangle WindowBounds(bool note)
        {
            if (Height < D(155)) {
                int gap = D(8), width = (Width - 3 * gap) / 2;
                int inset = Math.Min(gap, Height / 8);
                return new Rectangle(note ? gap : gap * 2 + width, inset, width, Height - 2 * inset);
            }
            int w = Width * 61 / 100, h = Height * 61 / 100;
            int left = Width * 6 / 100, top = Height * 9 / 100;
            return new Rectangle(note ? left : Width - left - w, note ? top : Height - top - h, w, h);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        { if (e.Button == MouseButtons.Left) press = e.Location; base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        { try { base.OnMouseUp(e); } finally { press = null; } }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = WindowBounds(!notes).Contains(e.Location) && !WindowBounds(notes).Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        }
        protected override void OnClick(EventArgs e)
        {
            if (!press.HasValue || (WindowBounds(!notes).Contains(press.Value) && !WindowBounds(notes).Contains(press.Value))) {
                notes = !notes; Describe();
                ClearDesktop(); ClearFrame(true); Invalidate();
                if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.DescriptionChange, -1);
            }
            base.OnClick(e);
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e); owner = FindForm();
            if (owner != null) {
                owner.Resize += FormChanged;
                owner.VisibleChanged += FormChanged;
            }
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (owner != null) {
                owner.Resize -= FormChanged;
                owner.VisibleChanged -= FormChanged;
            }
            owner = null; SuspendPreview();
            base.OnHandleDestroyed(e);
        }
        void FormChanged(object sender, EventArgs args)
        {
            if (owner == null || !owner.Visible || owner.WindowState == FormWindowState.Minimized) SuspendPreview();
            else if (Visible) Invalidate();
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) SuspendPreview();
            else Invalidate();
        }
        protected override void OnSizeChanged(EventArgs e)
        { base.OnSizeChanged(e); ClearDesktop(); ClearFrame(false); }
        protected override void OnFontChanged(EventArgs e)
        { base.OnFontChanged(e); ClearDesktop(); }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        { dpi = Math.Max(1, (int)Math.Round(dpi * factor.Width)); base.ScaleControl(factor, specified); ClearDesktop(); ClearFrame(false); }

        bool Showing()
        {
            if (!IsHandleCreated || !Visible || owner == null || owner.WindowState == FormWindowState.Minimized) return false;
            var clip = ClientRectangle;
            for (Control child = this; child.Parent != null; child = child.Parent) {
                clip.Offset(child.Location); clip.Intersect(child.Parent.ClientRectangle);
                if (clip.Width <= 0 || clip.Height <= 0) return false;
            }
            return true;
        }
        FocusIndicatorVisual SampleFrame(bool note, bool thumbnail)
        {
            var target = new FocusIndicatorTarget { Frame = WindowBounds(note), Corner = D(6), Dpi = dpi, Monitors = new[] { ClientRectangle } };
            var effect = contrast ? FocusLightingMode.None : Lighting;
            var result = FocusIndicatorVisual.Create(target, FrameStyle, AccentPreset, Ui.Dark, false, (int)effect, (int)Finish);
            return thumbnail ? FocusIndicatorVisual.ColorPreviewFrame(result, AccentPreset) : result;
        }
        static Bitmap CompareFrame(FocusIndicatorVisual frame, Bitmap prior, ref FocusIndicatorLightingRenderer cache)
        {
            if (!FocusIndicatorPaint.Premium(frame))
                return prior == null ? FocusIndicatorPaint.Render(frame) : FocusIndicatorPaint.RenderReuse(frame, 1, 0, prior);
            if (cache == null) cache = new FocusIndicatorLightingRenderer(frame);
            else cache.RecolorSample(frame);
            return cache.Render(1, 0);
        }
        void PrepareFrame()
        {
            visual = SampleFrame(notes, hover);
            if (visual == null) return;
            // Color comparison is stationary. Both borders are complete on
            // the first paint, even while the user drags the picker rapidly.
            if (comparing) {
                var back = SampleFrame(!notes, !hover);
                if (back != null) {
                    backBounds = back.Bounds;
                    backPixels = CompareFrame(back, backPixels, ref backRenderer);
                }
                pixels = CompareFrame(visual, pixels, ref renderer);
                return;
            }
            if (FocusIndicatorPaint.Premium(visual)) renderer = new FocusIndicatorLightingRenderer(visual);
            bool live = Showing();
            if (!motion.Visible) {
                clock.Restart();
                motion.Show(0, live, visual.Lighting);
                flow.Show(0);
            }
            PaintSample(live);
        }
        void PaintSample(bool live)
        {
            long now = clock.ElapsedMilliseconds;
            double progress = motion.Value(now);
            bool allowed = live && FocusAppearance.Travels(visual.Lighting) && FocusIndicatorNative.AnimationsAllowed();
            double phase = flow.Sample(now, visual.Lighting, allowed);
            if (renderer != null) pixels = renderer.Render(progress, phase, motion.Strength);
            else if (pixels != null) FocusIndicatorPaint.RenderReuse(visual, progress, motion.Strength, pixels);
            else pixels = FocusIndicatorPaint.Render(visual, progress, phase, motion.Strength);
            timer.Interval = motion.Active ? 16 : 33;
            timer.Enabled = live && (motion.Active || flow.Active);
        }
        void Tick(object sender, EventArgs e)
        {
            if (visual == null || !Showing()) { SuspendPreview(); return; }
            PaintSample(true); Invalidate(visual.Bounds);
        }
        internal void SuspendPreview()
        {
            press = null;
            ClearFrame(true); ClearDesktop();
        }
        void ClearFrame(bool restart)
        {
            timer.Stop();
            if (restart) { motion.Hide(); flow.Hide(); clock.Reset(); }
            if (renderer != null) renderer.Dispose();
            else if (pixels != null) pixels.Dispose();
            if (backRenderer != null) backRenderer.Dispose();
            else if (backPixels != null) backPixels.Dispose();
            backRenderer = null; backPixels = null;
            renderer = null; visual = null; pixels = null;
        }
        void ClearDesktop()
        { if (desktop != null) desktop.Dispose(); desktop = null; }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < D(110) || Height < D(36)) { e.Graphics.Clear(Ui.Card); return; }
            if (desktop == null) {
                // GDI text is opaque. Don't treat its unused alpha bytes as
                // holes when this cached background is composited by GDI+.
                desktop = new Bitmap(Width, Height, PixelFormat.Format32bppRgb);
                using (Graphics g = Graphics.FromImage(desktop)) {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Ui.Card);
                    using (var clip = NativeChrome.Rounded(ClientRectangle, D(6))) g.SetClip(clip);
                    if (!contrast) {
                        using (var wall = SetupScene.CreateWallpaper(false)) g.DrawImage(wall, ClientRectangle);
                        using (var shade = new SolidBrush(Ui.Dark ? Color.FromArgb(148, 16, 24, 48) : Color.FromArgb(141, 235, 241, 255)))
                            g.FillRectangle(shade, ClientRectangle);
                    }
                    DrawWindow(g, !notes); DrawWindow(g, notes);
                }
            }
            // The renderer stamps each bitmap with its target DPI. GDI+
            // DrawImageUnscaled still converts physical units when the paint
            // DC has a different DPI. Both layers already use client pixels.
            e.Graphics.DrawImage(desktop, ClientRectangle, 0, 0, desktop.Width, desktop.Height, GraphicsUnit.Pixel);
            if (FrameStyle != FocusIndicatorMode.Off && visual == null) PrepareFrame();
            if (backPixels != null) {
                // Reuse the cached desktop. Mask off the foreground window so
                // the rear edge never cuts through its title or contents.
                var state = e.Graphics.Save();
                using (var front = NativeChrome.Rounded(WindowBounds(notes), D(6)))
                    e.Graphics.SetClip(front, CombineMode.Exclude);
                e.Graphics.DrawImage(backPixels, backBounds, 0, 0, backPixels.Width, backPixels.Height, GraphicsUnit.Pixel);
                e.Graphics.Restore(state);
            }
            if (visual != null && pixels != null)
                e.Graphics.DrawImage(pixels, visual.Bounds, 0, 0, pixels.Width, pixels.Height, GraphicsUnit.Pixel);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -D(4), -D(4)), Ui.Text, Ui.Card);
        }

        void DrawWindow(Graphics g, bool note)
        {
            Rectangle box = WindowBounds(note);
            int inset = D(11), bar = Math.Min(D(32), box.Height < D(55) ? box.Height : box.Height / 2), icon = Math.Min(D(15), bar / 2);
            using (var shape = NativeChrome.Rounded(box, D(6))) {
                if (!contrast) {
                    for (int i = 1; i <= 4; i++) {
                        var shadow = Rectangle.Inflate(box, D(i), D(i)); shadow.Offset(0, D(i));
                        using (var path = NativeChrome.Rounded(shadow, D(6 + i)))
                        using (var fill = new SolidBrush(Color.FromArgb(16, Color.Black))) g.FillPath(fill, path);
                    }
                }
                using (var fill = new SolidBrush(Ui.Surface)) g.FillPath(fill, shape);
                var state = g.Save();
                g.SetClip(shape, CombineMode.Intersect);
                using (var cap = new SolidBrush(Ui.Hover)) g.FillRectangle(cap, box.X, box.Y, box.Width, bar);
                g.Restore(state);
                using (var line = new Pen(Ui.Line)) g.DrawPath(line, shape);
            }
            int left = box.X + inset, center = box.Top + bar / 2;
            using (var text = new Font("Segoe UI", Math.Max(D(10), Math.Min(D(12), (box.Height - bar) / 5)), FontStyle.Regular, GraphicsUnit.Pixel))
            using (var title = new Font(text, FontStyle.Bold))
            using (var pen = new Pen(Ui.Muted, D(1))) {
                if (note) {
                    using (var ink = new Pen(contrast ? Ui.Text : Ui.Dark ? Color.LightSkyBlue : Color.SteelBlue, D(1))) {
                        g.DrawRectangle(ink, left, center - icon / 2, icon - D(3), icon);
                        for (int i = -1; i <= 1; i++) g.DrawLine(ink, left + D(3), center + i * D(3), left + icon - D(6), center + i * D(3));
                    }
                } else SetupScene.DrawFolder(g, left, center - icon / 2, icon, contrast);
                int x = box.Right - inset - D(5), d = D(4);
                g.DrawLine(pen, x-d, center-d, x+d, center+d); g.DrawLine(pen, x-d, center+d, x+d, center-d);
                if (box.Width > D(177)) {
                    g.DrawRectangle(pen, x - D(22) - d, center - d, 2*d, 2*d);
                    g.DrawLine(pen, x - D(44) - d, center, x - D(44) + d, center);
                    x -= D(44);
                }
                int start = left + icon + D(7);
                DrawText(g, note ? "Notes" : "Projects", title, start, box.Y, x - start - D(8), bar, Ui.Text);
                string[] lines = note ? new[] { "To do", "Review draft", "Edit photos", "Send files" } : new[] { "Design", "Photos", "Receipts" };
                int row = (box.Height - bar - D(9)) / lines.Length;
                if (row < text.Height) {
                    int count = (box.Height - bar - D(9)) / Math.Max(1, text.Height);
                    if (count <= 0) return;
                    Array.Resize(ref lines, count);
                    row = (box.Height - bar - D(9)) / count;
                }
                for (int i = 0; i < lines.Length; i++) {
                    int y = box.Top + bar + D(5) + row * i;
                    bool heading = note && i == 0;
                    if (!note) SetupScene.DrawFolder(g, left, y + (row - icon) / 2, icon, contrast);
                    else if (!heading) {
                        int top = y + (row - D(10)) / 2;
                        g.DrawRectangle(pen, left, top, D(10), D(10));
                        if (i == 1) g.DrawLines(pen, new[] { new Point(left + D(2), top + D(5)),
                            new Point(left + D(4), top + D(8)), new Point(left + D(9), top + D(2)) });
                    }
                    int tx = heading ? left : start;
                    DrawText(g, lines[i], heading ? title : text, tx, y, box.Right - tx - inset, row, note && i == 1 ? Ui.Muted : Ui.Text);
                }
            }
        }
        static void DrawText(Graphics g, string value, Font font, int x, int y, int width, int height, Color color)
        {
            if (width > 0) TextRenderer.DrawText(g, value, font, new Rectangle(x, y, width, height), color,
                TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed) { SuspendPreview(); timer.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
