using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace TaskbarSelect
{
    // Everything inside the monitors is painted by this control. Pointer input
    // changes only the illustration and its accompanying setup status text.
    internal sealed class SetupScene : Control
    {
        const float SceneWidth = 588;
        const float SceneHeight = 204;
        const float RightMonitor = 306;
        const int MotionMilliseconds = 320;
        static readonly Color Mint = Color.FromArgb(153, 233, 193);
        static readonly Color Charcoal = Color.FromArgb(25, 29, 36);
        static readonly RectangleF FolderButton = new RectangleF(137, 137, 44, 33);
        static readonly RectangleF PracticeFolder = new RectangleF(121, 138, 40, 31);

        enum PracticeTarget { Outside, Icon, Bridge, Thumbnail }

        readonly bool intro;
        readonly Timer introTimer;
        readonly Timer motion;
        readonly Stopwatch elapsed = new Stopwatch();
        Bitmap blueWallpaper, violetWallpaper;
        bool frame = true, focusOnlyDone, showingExample;
        PracticeTarget practiceTarget;
        bool PopupOpen { get { return practiceTarget != PracticeTarget.Outside || showingExample; } }
        bool OfferBothTargets { get { return gesture == "focus" && !focusOnlyDone; } }
        string gesture = "start";
        float windowX = RightMonitor, motionFrom = RightMonitor, motionTo = RightMonitor;

        // Follow the destination, even if another click arrives mid-animation.
        internal bool ProjectsOnRight { get { return motionTo == RightMonitor; } }
        internal bool HasMoved { get; private set; }
        float PracticeOffset { get { return ProjectsOnRight ? 0 : RightMonitor; } }

        internal event Action<string> ActionChanged;

        internal SetupScene(bool intro)
        {
            this.intro = intro;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Color.Transparent;
            Margin = Padding.Empty;
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
            AccessibleName = intro ? "Projects moving between two illustrated monitors" : "Practice moving the Projects folder between monitors";
            motion = new Timer { Interval = 16 };
            motion.Tick += Animate;
            if (intro) {
                introTimer = new Timer();
                introTimer.Tick += AdvanceIntro;
            }
        }

        internal void ShowGesture(string action, bool showFrame, bool focusOnly, bool example)
        {
            if (intro || IsDisposed) return;
            if (example || (action != "open" && action != "peek")) ResetPopup();
            showingExample = example && action == "peek";
            gesture = action;
            frame = showFrame;
            focusOnlyDone = focusOnly;
            if (action == "start") {
                HasMoved = false;
                MoveWindow(RightMonitor, false);
            } else if (action == "move") {
                HasMoved = true;
                MoveWindow(PracticeOffset, true);
            } else Invalidate();
        }

        void ResetPopup()
        {
            showingExample = false;
            practiceTarget = PracticeTarget.Outside;
            Cursor = Cursors.Default;
        }

        // One clock drives the pointer, window, frame and captions. A pause
        // freezes the whole picture, including a move between the two screens.
        const int LeftCue = 640, ClickLeft = 1480, Find = 3080;
        const int RightCue = Find + 640, OpenCard = RightCue + 390, Peek = OpenCard + 360;
        const int FocusCue = Peek + 1870, ClickCard = FocusCue + 1020;
        const int Return = ClickCard + 1830, BackAtIcon = Return + 390, ClickRight = BackAtIcon + 820;
        const int Cycle = ClickRight + 1770, Press = 145;
        readonly Stopwatch introClock = new Stopwatch();
        bool introStarted, introPaused, introAnimates, manual;
        int introTime, introOffset;
        internal bool IntroPlaying { get { return intro && introTimer.Enabled; } }
        internal string IntroStep {
            get { return introTime < Find ? "move" : introTime < FocusCue ? "find" : introTime < Return ? "focus" : "return"; }
        }
        bool IntroPeeking { get { return introTime >= Peek && introTime < ClickCard; } }
        bool IntroPopup { get { return introTime >= OpenCard && introTime < ClickCard; } }
        bool IntroPressed {
            get {
                return (introTime >= ClickLeft - Press && introTime < ClickLeft) ||
                    (introTime >= ClickCard - Press && introTime < ClickCard) ||
                    (introTime >= ClickRight - Press && introTime < ClickRight);
            }
        }
        float IntroTarget {
            get {
                if (manual) return motionTo;
                if (introTime >= LeftCue && introTime < Find) return 0;
                if (introTime >= RightCue && introTime < ClickCard || introTime >= BackAtIcon) return RightMonitor;
                return -1;
            }
        }

        internal void PlayIntro()
        {
            if (!intro || IsDisposed || Disposing || !Visible || IntroPlaying) return;
            if (!introStarted) {
                introStarted = true;
                introAnimates = FocusIndicatorNative.AnimationsAllowed();
                introPaused = !introAnimates;
            }
            if (introPaused) { NotifyAction(IntroStep); return; }
            manual = false;
            motion.Stop();
            introOffset = introTime;
            introClock.Restart();
            AdvanceIntro(null, EventArgs.Empty);
        }

        internal void SuspendIntro()
        {
            introTimer.Stop();
            introClock.Stop();
        }

        internal void ToggleIntro()
        {
            if (IntroPlaying) {
                SuspendIntro();
                introPaused = true;
                NotifyAction(IntroStep);
            } else {
                introPaused = false;
                PlayIntro();
            }
        }

        float Tween(int start, int duration)
        {
            if (introTime < start) return 0;
            if (!introAnimates || introTime >= start + duration) return 1;
            float t = (introTime - start) / (float)duration;
            return t * t * (3 - 2 * t);
        }

        // Sleep through still frames. Only the pointer and folder travel need
        // frequent redraws, even when the wizard is left open for a long time.
        static readonly int[] Cuts = {
            LeftCue, ClickLeft - Press, ClickLeft, ClickLeft + MotionMilliseconds,
            Find, RightCue, OpenCard, Peek, FocusCue, ClickCard - Press, ClickCard,
            Return, BackAtIcon, ClickRight - Press, ClickRight, ClickRight + MotionMilliseconds, Cycle
        };
        void AdvanceIntro(object sender, EventArgs e)
        {
            if (IsDisposed || Disposing || introPaused || !Visible) { introTimer.Stop(); return; }
            var host = FindForm();
            if (host != null && host.WindowState == FormWindowState.Minimized) {
                introTimer.Interval = 500;
                introTimer.Start();
                return;
            }
            string previous = IntroStep;
            introTime = (int)((introOffset + introClock.ElapsedMilliseconds) % Cycle);
            motionTo = introTime < ClickLeft || introTime >= ClickRight ? RightMonitor : 0;
            windowX = RightMonitor * (1 - Tween(ClickLeft, MotionMilliseconds) + Tween(ClickRight, MotionMilliseconds));
            bool moving = introTime < LeftCue || (introTime >= Find && introTime < RightCue) ||
                (introTime >= OpenCard && introTime < Peek) || (introTime >= Return && introTime < BackAtIcon) ||
                (introTime >= ClickLeft && introTime < ClickLeft + MotionMilliseconds) ||
                (introTime >= ClickRight && introTime < ClickRight + MotionMilliseconds);
            int delay = 16;
            if (!introAnimates || !moving)
                foreach (int cut in Cuts) if (cut > introTime) { delay = Math.Max(16, cut - introTime); break; }
            introTimer.Interval = delay;
            introTimer.Start();
            if (sender == null || IntroStep != previous) NotifyAction(IntroStep);
            Invalidate();
        }

        void SelectFolder(bool right)
        {
            SuspendIntro();
            introPaused = manual = true;
            introTime = (right ? ClickRight : ClickLeft) + MotionMilliseconds;
            MoveWindow(right ? RightMonitor : 0, true);
            NotifyAction(right ? "right" : "left");
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible && !Disposing && !IsDisposed) {
                if (introTimer != null) SuspendIntro();
                if (!intro) ResetPopup();
                if (!intro || motion.Enabled) MoveWindow(motionTo, false);
            }
            base.OnVisibleChanged(e);
            if (Visible && introStarted) PlayIntro();
        }

        void NotifyAction(string action)
        {
            var handler = ActionChanged;
            if (handler != null) handler(action);
        }

        void MoveWindow(float destination, bool animate)
        {
            if (animate && motion.Enabled && destination == motionTo) { Invalidate(); return; }
            motion.Stop();
            elapsed.Reset();
            motionTo = destination;
            if (animate && windowX != destination && Visible && FocusIndicatorNative.AnimationsAllowed()) {
                motionFrom = windowX;
                elapsed.Start();
                motion.Start();
            } else windowX = destination;
            Invalidate();
        }

        void Animate(object sender, EventArgs e)
        {
            float progress = Math.Min(1, elapsed.ElapsedMilliseconds / (float)MotionMilliseconds);
            float remaining = 1 - progress;
            windowX = motionTo + (motionFrom - motionTo) * remaining * remaining * remaining;
            if (progress == 1 || !Visible) {
                motion.Stop();
                elapsed.Reset();
                windowX = motionTo;
            }
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            PointF point = ToScene(e.Location);
            if (intro) {
                Cursor = FolderAt(point) >= 0 ? Cursors.Hand : Cursors.Default;
                return;
            }
            TrackPractice(PracticeHit(point));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!intro && !Disposing && !IsDisposed) TrackPractice(PracticeTarget.Outside);
            Cursor = Cursors.Default;
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            PointF point = ToScene(e.Location);
            if (intro) {
                int folder = FolderAt(point);
                if (e.Button == MouseButtons.Left && folder >= 0) {
                    SelectFolder(folder == 1);
                }
            } else {
                PracticeTarget hit = PracticeHit(point);
                if (hit == PracticeTarget.Thumbnail && e.Button == MouseButtons.Right) NotifyAction("focus");
                if ((hit == PracticeTarget.Icon || hit == PracticeTarget.Thumbnail) && e.Button == MouseButtons.Left)
                    NotifyAction("move");
            }
        }

        PracticeTarget PracticeHit(PointF point)
        {
            if (focusOnlyDone) return PracticeTarget.Outside;
            point.X -= PracticeOffset;
            if (PracticeFolder.Contains(point)) return PracticeTarget.Icon;
            if (!PopupOpen) return PracticeTarget.Outside;
            var card = Thumbnail(ClientCompactness);
            // Only the arrow cues extend the hit area above the thumbnail.
            if (point.X < card.Left || point.X >= card.Right || point.Y < (OfferBothTargets ? card.Top : 9))
                return PracticeTarget.Outside;
            if (point.Y < card.Bottom) return PracticeTarget.Thumbnail;
            // Keep the popup open across the few pixels between it and the taskbar.
            return point.Y < PracticeFolder.Top ? PracticeTarget.Bridge : PracticeTarget.Outside;
        }

        void TrackPractice(PracticeTarget target)
        {
            if (focusOnlyDone || (target == practiceTarget && !showingExample)) return;
            practiceTarget = target;
            showingExample = false;
            Cursor = target == PracticeTarget.Icon || target == PracticeTarget.Thumbnail ? Cursors.Hand : Cursors.Default;
            // Only the preview belongs to the pointer. Focus belongs to the window.
            if (gesture == "focus") { Invalidate(); return; }
            string next = target == PracticeTarget.Outside ? "leave" :
                target == PracticeTarget.Thumbnail && frame ? "peek" : "open";
            if (gesture != next) NotifyAction(next);
            else Invalidate();
        }

        static int FolderAt(PointF point)
        {
            if (FolderButton.Contains(point)) return 0;
            return FolderButton.Contains(point.X - RightMonitor, point.Y) ? 1 : -1;
        }

        RectangleF Viewport
        {
            get {
                float dpi = DeviceDpi / 96f;
                float scaleY = Math.Min(dpi, ClientSize.Height / SceneHeight);
                float scaleX = Math.Min(scaleY, ClientSize.Width / SceneWidth);
                scaleY = Math.Min(scaleY, scaleX * 1.29f);
                var size = new SizeF(SceneWidth * scaleX, SceneHeight * scaleY);
                return new RectangleF((ClientSize.Width - size.Width) / 2f, (ClientSize.Height - size.Height) / 2f, size.Width, size.Height);
            }
        }

        float ClientCompactness { get { return Compactness(Viewport.Width); } }

        float Compactness(float viewportWidth)
        {
            float preferred = SceneWidth * DeviceDpi / 96f;
            return Math.Max(0, Math.Min(1, (1 - viewportWidth / preferred) * 2.25f));
        }

        PointF ToScene(Point point)
        {
            RectangleF area = Viewport;
            if (area.Width <= 0 || area.Height <= 0) return new PointF(-1, -1);
            return new PointF((point.X - area.X) * SceneWidth / area.Width, (point.Y - area.Y) * SceneHeight / area.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            RectangleF area = Viewport;
            if (area.Width < 1 || area.Height < 1) return;
            Graphics graphics = e.Graphics;
            GraphicsState before = graphics.Save();
            graphics.TranslateTransform(area.X, area.Y);
            graphics.ScaleTransform(area.Width / SceneWidth, area.Height / SceneHeight);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            bool contrast = SystemInformation.HighContrast;
            float compact = Compactness(area.Width);
            if (!contrast) {
                if (blueWallpaper == null) blueWallpaper = CreateWallpaper(false);
                if (violetWallpaper == null) violetWallpaper = CreateWallpaper(true);
            }
            DrawMonitor(graphics, 0, blueWallpaper, compact, contrast);
            DrawMonitor(graphics, RightMonitor, violetWallpaper, compact, contrast);
            if (!intro && !focusOnlyDone) {
                graphics.TranslateTransform(PracticeOffset, 0);
                if (PopupOpen) DrawThumbnail(graphics, compact, contrast);
                if (!PopupOpen || OfferBothTargets) DrawFolderCue(graphics, compact, contrast);
                if (showingExample) DrawPointer(graphics, 159, 99);
            }
            if (intro) DrawIntroCues(graphics, compact, contrast);
            graphics.Restore(before);
        }

        void DrawMonitor(Graphics graphics, float x, Bitmap wallpaper, float compact, bool contrast)
        {
            Color metalDark = contrast ? SystemColors.WindowText : Rgb(0x262b32);
            Color metalLight = contrast ? SystemColors.WindowText : Rgb(0x606975);
            var stem = new RectangleF(x + 122, 171, 39, 29);
            var foot = new RectangleF(x + 82, 198, 118, 6);
            using (var baseShade = new LinearGradientBrush(stem, metalDark, metalLight, LinearGradientMode.Vertical))
                graphics.FillRectangle(baseShade, stem);
            using (var baseShade = new LinearGradientBrush(foot, metalLight, metalDark, LinearGradientMode.Vertical))
            using (var shape = NativeChrome.Rounded(foot, 4)) graphics.FillPath(baseShade, shape);

            var bezel = new RectangleF(x + 0.5f, 0.5f, 281, 176);
            FillRounded(graphics, Offset(bezel, 0, 2), 9, Color.FromArgb(Ui.Dark ? 55 : 36, Color.Black));
            Panel(graphics, bezel, 8, contrast ? SystemColors.Window : Rgb(0x111822),
                contrast ? SystemColors.WindowText : Rgb(0x606b7a), 1);

            var screen = new RectangleF(x + 5, 5, 272, 164);
            GraphicsState before = graphics.Save();
            using (var shape = NativeChrome.Rounded(screen, 4)) graphics.SetClip(shape, CombineMode.Intersect);
            if (contrast) Fill(graphics, SystemColors.Window, screen);
            else graphics.DrawImage(wallpaper, screen);
            if (Math.Abs(windowX - x) < 258) DrawProjects(graphics, windowX, compact, contrast, false);
            DrawTaskbar(graphics, x, contrast);
            graphics.Restore(before);
        }

        void DrawProjects(Graphics graphics, float x, float compact, bool contrast, bool miniature)
        {
            var bounds = new RectangleF(x + 39 - compact * 12, 21, 203 + compact * 25, 106);
            Color paper = contrast ? SystemColors.Window : Rgb(0xf6f8fc);
            Color text = contrast ? SystemColors.WindowText : Rgb(0x142035);
            Color quiet = contrast ? SystemColors.WindowText : Rgb(0xd4dce9);
            FillRounded(graphics, Offset(bounds, 0, 3), 9, Color.FromArgb(55, Color.Black));
            GraphicsState before = graphics.Save();
            using (var shape = NativeChrome.Rounded(bounds, 8)) graphics.SetClip(shape, CombineMode.Intersect);
            Fill(graphics, paper, bounds);
            Fill(graphics, contrast ? SystemColors.Window : Rgb(0xdfe7f3), new RectangleF(bounds.X, bounds.Y, bounds.Width, 34));
            Fill(graphics, contrast ? SystemColors.Window : Rgb(0xecf1f8), new RectangleF(bounds.X, bounds.Y + 34, 50, 72));
            DrawFolder(graphics, bounds.X + 14, bounds.Y + 11, 12, contrast);
            DrawText(graphics, "Projects", new RectangleF(bounds.X + 33, bounds.Y + 1, bounds.Width - 58, 32),
                text, 12 + 5 * compact, FontStyle.Bold, false);
            using (var pen = new Pen(text, 1)) {
                float close = bounds.Right - 19;
                graphics.DrawLine(pen, close - 3, bounds.Y + 15, close + 3, bounds.Y + 21);
                graphics.DrawLine(pen, close + 3, bounds.Y + 15, close - 3, bounds.Y + 21);
            }
            for (int row = 0; row < 3; row++) {
                float y = bounds.Y + 49 + row * 16;
                Fill(graphics, quiet, new RectangleF(bounds.X + 9, y, 31, 5));
                DrawFolder(graphics, bounds.X + 65, y - 1, 13, contrast);
                float lineWidth = row == 1 ? 54 : row == 0 ? 82 : 73;
                Fill(graphics, contrast ? SystemColors.WindowText : Rgb(0xb0bcd0), new RectangleF(bounds.X + 89, y, lineWidth, 7));
            }
            graphics.Restore(before);
            bool highlight = !miniature && (intro || (frame && (HasMoved || gesture == "peek" || gesture == "focus")));
            Color outline = highlight ? (contrast ? SystemColors.Highlight : (intro ? IntroPeeking : gesture == "peek") ? Rgb(0xff6876) : Mint) :
                contrast ? SystemColors.WindowText : Rgb(0x8795ac);
            if (highlight && !contrast)
                StrokeRounded(graphics, RectangleF.Inflate(bounds, 2, 2), 10, Color.FromArgb(86, outline), 4);
            StrokeRounded(graphics, bounds, 8, outline, highlight ? 3 : 1);
        }

        void DrawTaskbar(Graphics graphics, float x, bool contrast)
        {
            Color icon = contrast ? SystemColors.WindowText : Rgb(0xbad0e7);
            Color blue = contrast ? SystemColors.WindowText : Rgb(0x55b5f3);
            Color taskbar = contrast ? SystemColors.Window : Color.FromArgb(228, Rgb(0x131a31));
            Fill(graphics, taskbar, new RectangleF(x + 5, 139, 272, 30));
            using (var pen = new Pen(contrast ? icon : Color.FromArgb(75, Rgb(0x6d8fb4))))
                graphics.DrawLine(pen, x + 5, 139, x + 277, 139);

            float start = x + (intro ? 72 : 60);
            for (int column = 0; column < 2; column++)
                for (int row = 0; row < 2; row++)
                    Fill(graphics, blue, new RectangleF(start + column * 8.5f, 146 + row * 8.5f, 7.2f, 7.2f));

            float search = x + (intro ? 114 : 103);
            using (var pen = new Pen(icon, 1.25f)) {
                graphics.DrawEllipse(pen, search - 5, 148, 10, 10);
                graphics.DrawLine(pen, search + 3.5f, 157, search + 7.5f, 161);
            }
            using (var orb = new LinearGradientBrush(new RectangleF(x + 193, 146, 16, 16), Rgb(0x31edd4), Rgb(0x0763c7), 73f)) {
                if (contrast) graphics.DrawEllipse(SystemPens.WindowText, x + 193, 146, 16, 16);
                else graphics.FillEllipse(orb, x + 193, 146, 16, 16);
            }
            if (!contrast) using (var shadow = new SolidBrush(Color.FromArgb(145, Rgb(0x193bb2))))
                graphics.FillPie(shadow, x + 194, 148, 14, 13, 24, 108);

            bool active = x == (windowX < RightMonitor / 2 ? 0 : RightMonitor);
            Color accent = contrast ? SystemColors.WindowText : Mint;
            float center = x + (intro ? 159 : 141);
            var button = new RectangleF(center - 16, 139, 33, 30);
            bool target = intro && x == IntroTarget;
            bool pressed = target && IntroPressed && !IntroPopup;
            Color fill = contrast ? SystemColors.Window : Rgb(pressed ? 0x35606a : target ? 0x23444d : 0x303753);
            FillRounded(graphics, button, 7, fill);
            if (target) {
                if (!contrast) StrokeRounded(graphics, RectangleF.Inflate(button, 3, 3), 10, Color.FromArgb(85, accent), 2.5f);
                StrokeRounded(graphics, button, 7, accent, 2);
            }
            DrawFolder(graphics, center - 9, 143, 20, contrast);
            if (active) FillRounded(graphics, new RectangleF(center - 7, 165, 15, 2.8f), 1.4f, contrast ? icon : Rgb(0x77d5ee));
        }

        static RectangleF Thumbnail(float compact)
        {
            float half = 73 + 18 * compact;
            return new RectangleF(141 - half, 47, half * 2, 86);
        }

        void DrawThumbnail(Graphics graphics, float compact, bool contrast)
        {
            RectangleF bounds = Thumbnail(compact);
            Color target = contrast ? SystemColors.Highlight : Rgb(0xffdb69);
            Color ink = contrast ? SystemColors.WindowText : Color.White;
            FillRounded(graphics, Offset(bounds, 0, 3), 8, Color.FromArgb(90, Color.Black));
            Panel(graphics, bounds, 8, contrast ? SystemColors.Window : Rgb(0x242935), target, 2.5f);
            DrawFolder(graphics, bounds.X + 11, bounds.Y + 5, 16, contrast);
            DrawText(graphics, "Projects", new RectangleF(bounds.X + 32, bounds.Y, bounds.Width - 35, 26),
                ink, 13 + 4 * compact, FontStyle.Bold, false);

            // A miniature of the same folder as the full window on the right.
            GraphicsState saved = graphics.Save();
            graphics.TranslateTransform(141, bounds.Y + 52);
            graphics.ScaleTransform(.48f, .48f);
            graphics.TranslateTransform(-140.5f, -74);
            DrawProjects(graphics, 0, 0, contrast, true);
            graphics.Restore(saved);

            if (intro) {
                DrawCallout(graphics, IntroStep == "find" ? "Hover" : "Right-click", 9, compact, contrast, target);
            } else if (!OfferBothTargets) {
                string action = gesture == "peek" || !frame ? "Right-click here" : "Hover here";
                DrawCallout(graphics, action, 9, compact, contrast, target);
            }
        }

        void DrawFolderCue(Graphics graphics, float compact, bool contrast)
        {
            Color target = contrast ? SystemColors.Highlight : Rgb(0xffdb69);
            StrokeRounded(graphics, PracticeFolder, 7, target, 2.5f);
            if (OfferBothTargets)
                DrawCallout(graphics, PopupOpen ? "Left-click either" : "Left-click the icon", 9, compact, contrast, target, arrow: false);
            else
                DrawCallout(graphics, "Folder icon", 99, compact, contrast, target);
        }

        static void DrawCallout(Graphics graphics, string action, float y, float compact, bool contrast, Color target, bool arrow = true)
        {
            float width = (arrow ? 144 : 178) + compact * 26;
            var tag = new RectangleF(141 - width / 2, y, width, 27);
            FillRounded(graphics, tag, 6, target);
            if (arrow) {
                using (var brush = new SolidBrush(target))
                    graphics.FillPolygon(brush, new[] { new PointF(131, y + 26), new PointF(151, y + 26), new PointF(141, y + 37) });
            }
            DrawText(graphics, action, tag, contrast ? SystemColors.HighlightText : Rgb(0x241c0b),
                15 + 4 * compact, FontStyle.Bold, true);
        }

        internal static void DrawFolder(Graphics graphics, float x, float y, float size, bool contrast)
        {
            var points = new[] { new PointF(x, y + size * .16f), new PointF(x + size * .39f, y + size * .16f),
                new PointF(x + size * .51f, y + size * .31f), new PointF(x + size * .90f, y + size * .31f),
                new PointF(x + size * .90f, y + size * .84f), new PointF(x, y + size * .84f) };
            using (var brush = new SolidBrush(contrast ? SystemColors.Window : Rgb(0xffdf80))) graphics.FillPolygon(brush, points);
            using (var pen = new Pen(contrast ? SystemColors.WindowText : Rgb(0xd69e32), Math.Max(0.7f, size / 18f))) graphics.DrawPolygon(pen, points);
            FillRounded(graphics, new RectangleF(x + size * .05f, y + size * .36f, size * .87f, size * .44f),
                size * .08f, contrast ? SystemColors.Window : Rgb(0xffcb55));
        }

        internal static void DrawGhostApps(Graphics graphics, float center, float y, Color accent, Color ink, bool contrast)
        {
            if (contrast) {
                var bounds = new RectangleF(center - 73, y - 4, 146, 40);
                graphics.FillRectangle(SystemBrushes.Window, bounds);
                graphics.DrawRectangle(SystemPens.WindowText, bounds.X, bounds.Y, bounds.Width, bounds.Height);
                ink = SystemColors.WindowText;
            } else {
                for (int i = -1; i <= 1; i++) {
                    GraphicsState slot = graphics.Save();
                    graphics.TranslateTransform(center + i * 48 - 20, y - 1);
                    ShelfPaint.Ground(graphics, new Size(40, 41), 96, false, false);
                    graphics.Restore(slot);
                }
            }
            DrawFolder(graphics, center - 61, y + 1, 28, contrast);
            DrawAppMark(graphics, center - 13, y + 2, 26, contrast ? ink : accent);
            GhostSearchPopup.DrawSearchIcon(graphics, Rectangle.Round(new RectangleF(center + 39, y + 4, 19, 19)), ink, 110);
        }

        internal static void DrawAppMark(Graphics graphics, float x, float y, float size, Color ink)
        {
            float weight = Math.Max(1, size * 0.075f);
            StrokeRounded(graphics, new RectangleF(x + size * .04f, y, size * .92f, size * .66f), size * .1f, ink, weight);
            using (var pen = new Pen(ink, weight) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                graphics.DrawLine(pen, x + size * .5f, y + size * .66f, x + size * .5f, y + size * .84f);
                graphics.DrawLine(pen, x + size * .31f, y + size * .84f, x + size * .69f, y + size * .84f);
                graphics.DrawLines(pen, new[] { new PointF(x + size * .35f, y + size * .33f),
                    new PointF(x + size * .46f, y + size * .43f), new PointF(x + size * .65f, y + size * .23f) });
            }
        }

        void DrawIntroCues(Graphics graphics, float compact, bool contrast)
        {
            if (manual) return;
            Color yellow = contrast ? SystemColors.Highlight : Rgb(0xffdb69);
            GraphicsState before = graphics.Save();
            if (IntroPopup) {
                graphics.TranslateTransform(RightMonitor + 18, 0);
                DrawThumbnail(graphics, compact, contrast);
            } else if (introTime < ClickLeft || (introTime >= Return && introTime < ClickRight)) {
                graphics.TranslateTransform((introTime < ClickLeft ? 0 : RightMonitor) + 18, 0);
                DrawCallout(graphics, "Left-click", 98, compact, contrast, yellow);
            }
            graphics.Restore(before);
            if (!introAnimates && introTime == 0 && !IntroPlaying) return;
            float across = 1 - Tween(0, LeftCue) + Tween(Find, RightCue - Find);
            float up = Tween(OpenCard, Peek - OpenCard) - Tween(Return, BackAtIcon - Return);
            float x = 164 + across * RightMonitor;
            float y = 153 - 27 * (float)Math.Sin(Math.PI * across) - 58 * up;
            before = graphics.Save();
            graphics.TranslateTransform(x, y);
            if (IntroPressed) {
                using (var pulse = new Pen(contrast ? SystemColors.Highlight : Rgb(0xffdb69), 2.4f))
                    graphics.DrawEllipse(pulse, -12, -12, 24, 24);
                graphics.ScaleTransform(.90f, .90f);
            }
            DrawPointer(graphics, 0, 0);
            graphics.Restore(before);
        }

        internal static void DrawPointer(Graphics graphics, float x, float y)
        {
            var points = new[] { new PointF(x, y), new PointF(x + 15, y + 6), new PointF(x + 8.8f, y + 7.7f),
                new PointF(x + 6.7f, y + 14.5f) };
            using (var pen = new Pen(Charcoal, 1.4f) { LineJoin = LineJoin.Round }) {
                graphics.FillPolygon(Brushes.White, points);
                graphics.DrawPolygon(pen, points);
            }
        }

        internal static Bitmap CreateWallpaper(bool violet)
        {
            var bitmap = new Bitmap(544, 328);
            using (var graphics = Graphics.FromImage(bitmap)) {
                graphics.ScaleTransform(2, 2);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var screen = new RectangleF(0, 0, 272, 164);
                using (var gradient = new LinearGradientBrush(screen, violet ? Rgb(0x6f3db0) : Rgb(0x70e2f4),
                    violet ? Rgb(0xf79ed1) : Rgb(0x2650de), violet ? 15f : 20f)) graphics.FillRectangle(gradient, screen);
                if (violet) DrawVioletWallpaper(graphics);
                else DrawBlueWallpaper(graphics);
            }
            return bitmap;
        }

        static void DrawBlueWallpaper(Graphics graphics)
        {
            using (var fold = new GraphicsPath()) {
                fold.AddBezier(13, 163, 86, 64, 195, 16, 277, 20);
                fold.AddLines(new[] { new PointF(277, 20), new PointF(277, 169), new PointF(13, 169) });
                fold.CloseFigure();
                FillFold(graphics, fold, new RectangleF(10, 12, 268, 154), 12f,
                    new[] { Rgb(0x38bdfb), Rgb(0x2753e4), Rgb(0x10266e), Rgb(0x3973ef) }, new[] { 0f, .67f, .85f, 1f });
            }
            using (var fold = new GraphicsPath()) {
                fold.AddBezier(30, 161, 76, 104, 127, 63, 171, 40);
                fold.AddBezier(171, 40, 193, 85, 190, 136, 170, 169);
                fold.AddLines(new[] { new PointF(170, 169), new PointF(30, 169) });
                fold.CloseFigure();
                FillFold(graphics, fold, new RectangleF(25, 42, 170, 124), 12f,
                    new[] { Rgb(0x74eafe), Rgb(0x1985fa), Rgb(0x142f99), Rgb(0x5bcbff) }, new[] { 0f, .51f, .86f, 1f });
            }
            using (var pen = new Pen(Color.FromArgb(90, Rgb(0x99eaff)), 1.1f))
                graphics.DrawBezier(pen, 13, 163, 86, 64, 195, 16, 277, 20);
            using (var fold = new GraphicsPath()) {
                fold.AddBezier(-2, 72, 27, 89, 54, 115, 101, 147);
                fold.AddLines(new[] { new PointF(101, 147), new PointF(128, 169), new PointF(-2, 169) });
                fold.CloseFigure();
                FillFold(graphics, fold, new RectangleF(-2, 72, 132, 98), 75f,
                    new[] { Rgb(0x77efff), Rgb(0x288cf6), Rgb(0x1265e3) }, new[] { 0f, .54f, 1f });
            }
        }

        static void DrawVioletWallpaper(Graphics graphics)
        {
            using (var fold = new GraphicsPath()) {
                fold.AddBezier(-3, 57, 13, 20, 28, 3, 53, -1);
                fold.AddBezier(53, -1, 115, -14, 144, 17, 177, 47);
                fold.AddBezier(177, 47, 190, 62, 195, 114, 211, 169);
                fold.AddLines(new[] { new PointF(211, 169), new PointF(41, 169) });
                fold.AddBezier(41, 169, 4, 127, -13, 102, -3, 57);
                fold.CloseFigure();
                FillFold(graphics, fold, new RectangleF(2, -4, 208, 171), 12f,
                    new[] { Rgb(0x3f1b81), Rgb(0x9c53ba), Rgb(0xf289ca), Rgb(0x773297), Rgb(0xd483bc) },
                    new[] { 0f, .24f, .34f, .38f, 1f });
            }
            using (var fold = new GraphicsPath()) {
                fold.AddBezier(78, -2, 52, 52, 70, 92, 116, 128);
                fold.AddBezier(116, 128, 139, 146, 180, 157, 205, 167);
                fold.AddLines(new[] { new PointF(205, 167), new PointF(235, 167) });
                fold.AddBezier(235, 167, 187, 122, 206, 87, 186, 51);
                fold.AddBezier(186, 51, 163, 12, 114, -14, 78, -2);
                fold.CloseFigure();
                FillFold(graphics, fold, new RectangleF(62, 0, 173, 164), 12f,
                    new[] { Rgb(0x4b1c79), Rgb(0x713296), Rgb(0xe485c0), Rgb(0xcc66a5) }, new[] { 0f, .27f, .72f, 1f });
            }
            using (var fold = new GraphicsPath()) {
                fold.AddBezier(141, 168, 158, 126, 222, 97, 276, 72);
                fold.AddLines(new[] { new PointF(276, 72), new PointF(276, 170), new PointF(141, 170) });
                fold.CloseFigure();
                FillFold(graphics, fold, new RectangleF(141, 72, 135, 98), 40f,
                    new[] { Rgb(0xd484c8), Rgb(0xffc2c0), Rgb(0xdf70a6) }, new[] { 0f, .48f, 1f });
            }
            using (var pen = new Pen(Color.FromArgb(93, Rgb(0xffd0ee)), 1.2f))
                graphics.DrawBezier(pen, -3, 57, 13, 20, 28, 3, 53, -1);
        }

        static void FillFold(Graphics graphics, GraphicsPath fold, RectangleF area, float angle, Color[] colors, float[] positions)
        {
            using (var gradient = new LinearGradientBrush(area, colors[0], colors[colors.Length - 1], angle)) {
                gradient.InterpolationColors = new ColorBlend { Colors = colors, Positions = positions };
                graphics.FillPath(gradient, fold);
            }
        }

        static Color Rgb(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }

        static RectangleF Offset(RectangleF bounds, float x, float y)
        {
            bounds.Offset(x, y);
            return bounds;
        }

        static void Fill(Graphics graphics, Color color, RectangleF bounds)
        {
            using (var brush = new SolidBrush(color)) graphics.FillRectangle(brush, bounds);
        }

        static void FillRounded(Graphics graphics, RectangleF bounds, float radius, Color color)
        {
            using (var shape = NativeChrome.Rounded(bounds, radius))
            using (var brush = new SolidBrush(color)) graphics.FillPath(brush, shape);
        }

        static void StrokeRounded(Graphics graphics, RectangleF bounds, float radius, Color color, float width)
        {
            using (var shape = NativeChrome.Rounded(bounds, radius))
            using (var pen = new Pen(color, width)) graphics.DrawPath(pen, shape);
        }

        static void Panel(Graphics graphics, RectangleF bounds, float radius, Color fill, Color line, float width)
        {
            using (var shape = NativeChrome.Rounded(bounds, radius)) {
                using (var brush = new SolidBrush(fill)) graphics.FillPath(brush, shape);
                using (var pen = new Pen(line, width)) graphics.DrawPath(pen, shape);
            }
        }

        static void DrawText(Graphics graphics, string text, RectangleF bounds, Color color, float size, FontStyle style, bool center)
        {
            using (var font = new Font("Segoe UI", size, style, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat(StringFormatFlags.NoWrap) { Alignment = center ? StringAlignment.Center : StringAlignment.Near,
                LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
                graphics.DrawString(text, font, brush, bounds, format);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                if (introTimer != null) introTimer.Dispose();
                if (motion != null) motion.Dispose();
                if (blueWallpaper != null) blueWallpaper.Dispose();
                if (violetWallpaper != null) violetWallpaper.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
