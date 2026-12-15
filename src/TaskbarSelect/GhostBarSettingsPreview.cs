using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TaskbarSelect
{
    // A schematic display only. Never opens a shelf or moves the desktop cursor.
    internal sealed class GhostBarSettingsPreview : Control
    {
        static readonly Display Sample = new Display { Width = 1280, Height = 720 };
        readonly Timer timer = new Timer();
        readonly Stopwatch clock = new Stopwatch();
        Bitmap wallpaper;
        int widthPx, heightPx, delayMs;
        bool playing, hovering, animate;
        float approach, lift;
        internal string Caption { get; private set; }
        internal event Action<string> CaptionChanged;
        internal bool Running { get { return timer.Enabled; } }

        internal GhostBarSettingsPreview()
        {
            AccessibleRole = AccessibleRole.Graphic;
            AccessibleName = "Ghost Bar preview";
            TabStop = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            timer.Tick += delegate { Advance(); };
            UpdateSample(WindowShelfPolicy.DefaultActivationWidth, WindowShelfPolicy.DefaultActivationHeight,
                WindowShelfPolicy.DefaultHoverDelayMs);
        }

        internal void UpdateSample(int width, int height, int delay)
        {
            if (widthPx == width && heightPx == height && delayMs == delay) return;
            widthPx = width; heightPx = height; delayMs = delay;
            Stop();
            AccessibleDescription = String.Format("Sample bottom edge. {0} px wide, {1} px high. Opens after {2} ms.", width, height, delay);
            Invalidate();
        }

        Rectangle ScreenArea
        {
            get {
                int trim = Math.Max(2, Width / 54);
                return new Rectangle(trim, trim, Math.Max(1, Width - trim * 2), Math.Max(1, Height - trim * 2 - Width / 18));
            }
        }
        internal Rectangle Band
        {
            get {
                Rectangle trigger = WindowShelfPolicy.Trigger(Sample, widthPx, heightPx), area = ScreenArea;
                int w = Math.Max(1, area.Width * trigger.Width / Sample.Width);
                // Keep even a 1px trigger legible when scaled down to a few inches.
                int h = Math.Max(2, area.Width / 68) + (int)Math.Round(area.Height * (trigger.Height - 1.0) / Sample.Height);
                return new Rectangle(area.Left + (area.Width - w) / 2, area.Bottom - h, w, h);
            }
        }
        void Describe(string text)
        {
            if (Caption == text) return;
            Caption = text;
            if (CaptionChanged != null) CaptionChanged(text);
        }
        internal void Play() { Start(false); }
        void Start(bool manual)
        {
            if (!Visible || IsDisposed) return;
            playing = !manual;
            hovering = manual;
            animate = FocusIndicatorNative.AnimationsAllowed();
            clock.Restart();
            Advance();
        }
        void Wait(int ms)
        {
            timer.Interval = Math.Max(1, ms);
            timer.Start();
        }
        void Advance()
        {
            if (!Visible || (!playing && !hovering)) { Stop(); return; }
            int elapsed = (int)clock.ElapsedMilliseconds;
            int travel = animate && playing ? 460 : 0;
            int open = elapsed - travel - delayMs;
            if (open >= 1950 && playing) { Stop(); return; }
            float t = travel == 0 ? 1 : Math.Min(1, elapsed / (float)travel);
            approach = t * t * (3 - 2 * t);
            lift = open < 0 ? 0 : animate ? 1 - (float)Math.Pow(1 - Math.Min(1, open / 180f), 3) : 1;
            if (elapsed < travel) { Describe("Moving to edge"); Wait(16); }
            else if (open < 0) { Describe(delayMs + " ms delay"); Wait(-open); }
            else {
                Describe("Ghost Bar open");
                if (lift < 1) Wait(16);
                else if (playing) Wait(1950 - open);
                else timer.Stop();
            }
            Invalidate();
        }
        internal void Stop()
        {
            timer.Stop();
            clock.Reset();
            playing = hovering = false;
            approach = lift = 0;
            Describe("Bottom center");
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (playing) return;
            if (Band.Contains(e.Location)) { if (!hovering) Start(true); }
            else if (hovering) Stop();
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hovering) Stop(); }
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) { Stop(); ReleaseWallpaper(); }
        }
        void ReleaseWallpaper() { if (wallpaper != null) { wallpaper.Dispose(); wallpaper = null; } }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); ReleaseWallpaper(); }
            base.Dispose(disposing);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 40 || Height < 30) return;
            var g = e.Graphics;
            bool contrast = SystemInformation.HighContrast;
            Rectangle area = ScreenArea, band = Band;
            float scale = Width / 265f, center = Width / 2f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var stand = new SolidBrush(contrast ? Ui.Text : Ui.Muted)) {
                g.FillRectangle(stand, center - 18 * scale, area.Bottom, 36 * scale, Height - area.Bottom);
                g.FillRectangle(stand, center - 48 * scale, Height - 3 * scale, 96 * scale, 3 * scale);
            }
            using (var bezel = NativeChrome.Rounded(new RectangleF(1, 1, Width - 2, Height - Width / 18 - 2), 8 * scale))
            using (var line = new Pen(contrast ? Ui.Text : Ui.Line)) {
                g.FillPath(contrast ? SystemBrushes.Window : Brushes.Black, bezel);
                g.DrawPath(line, bezel);
            }
            var state = g.Save();
            using (var screen = NativeChrome.Rounded(area, 4 * scale)) g.SetClip(screen, CombineMode.Intersect);
            if (!contrast) {
                if (wallpaper == null) wallpaper = SetupScene.CreateWallpaper(false);
                g.DrawImage(wallpaper, area);
            }
            if (lift < 1) using (var edge = new SolidBrush(Ui.Accent))
            using (var rim = new Pen(contrast ? Ui.Text : Color.FromArgb(140, Color.White))) {
                g.FillRectangle(edge, band);
                g.DrawLine(rim, band.Left, band.Top, band.Right - 1, band.Top);
            }
            if (lift > 0) {
                var art = g.Save();
                g.TranslateTransform(center, area.Bottom - 3 * scale);
                g.ScaleTransform(scale, scale);
                SetupScene.DrawGhostApps(g, 0, 5 - 51 * lift, Ui.Accent, Color.White, contrast);
                g.Restore(art);
            }
            if (!hovering && lift < 1) {
                g.TranslateTransform(center + area.Width * .19f * (1 - approach), area.Bottom - 2 - area.Height * .43f * (1 - approach));
                g.ScaleTransform(scale * .86f, -scale * .86f);
                SetupScene.DrawPointer(g, 0, 0);
            }
            g.Restore(state);
        }
    }
}
