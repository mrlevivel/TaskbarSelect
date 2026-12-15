using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed class DisplayMap : Panel
    {
        // Keep real buttons behind the canvas: monitor selection stays accessible to
        // keyboard users and assistive tools even though the monitor chrome is drawn here.
        sealed class DisplayTile : Button
        {
            internal bool Selected;
            internal bool? TaskbarVisible;
            internal bool Ghost;
            internal float Pulse;
            internal string Caption;
            bool hovering;
            internal DisplayTile()
            {
                FlatStyle = FlatStyle.Flat; UseVisualStyleBackColor = false;
                FlatAppearance.BorderSize = 0;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }
            protected override void OnMouseEnter(EventArgs e) { hovering = true; base.OnMouseEnter(e); Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { hovering = false; base.OnMouseLeave(e); Invalidate(); }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(Ui.Card);
                if (Width < 3 || Height < 3) return;
                float scale = DeviceDpi / 96f;
                bool highContrast = SystemInformation.HighContrast;
                bool highlighted = Selected || hovering;
                e.Graphics.SmoothingMode = highContrast ? SmoothingMode.None : SmoothingMode.AntiAlias;
                var bounds = new RectangleF(1, 1, Width - 3, Height - 3);
                Color fill = highContrast ? highlighted ? SystemColors.Highlight : SystemColors.Window :
                    Selected ? Blend(Ui.Hover, Ui.Accent, 0.08f) : hovering ? Ui.Hover : Ui.Surface;
                Color textColor = highContrast ? highlighted ? SystemColors.HighlightText : SystemColors.WindowText : Enabled ? Ui.Text : Ui.Muted;
                Color lineColor = highContrast ? textColor : Selected ? Ui.Accent : Blend(Ui.Line, Ui.Muted, 0.40f);
                using (var path = highContrast ? Square(bounds) : Rounded(bounds, 3 * scale)) {
                    using (var brush = new SolidBrush(fill)) e.Graphics.FillPath(brush, path);
                    using (var line = new Pen(lineColor, Selected ? Math.Max(1.5f, 1.5f * scale) : Math.Max(1, scale)))
                        e.Graphics.DrawPath(line, path);
                }
                Rectangle status = StatusBarBounds(Size, DeviceDpi);
                var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
                Color ink = !highContrast && Selected && Ui.Dark ? Ui.Accent : textColor;
                using (var caption = new Font(Font.FontFamily, 8.5f, FontStyle.Regular)) {
                    int labelWidth = TextRenderer.MeasureText(e.Graphics, Caption, caption,
                        new Size(Int32.MaxValue, Int32.MaxValue), flags).Width;
                    Rectangle number, label;
                    TileTextBounds(Size, DeviceDpi, TaskbarVisible == false && !Ghost, Font.Height,
                        new Size(labelWidth, caption.Height), out number, out label);
                    TextRenderer.DrawText(e.Graphics, Text, Font, number, ink, flags);
                    if (!label.IsEmpty)
                        TextRenderer.DrawText(e.Graphics, Caption, caption, label, Selected || highContrast ? ink : Ui.Muted, flags);
                }
                if (!TaskbarVisible.HasValue) {
                    using (var line = new Pen(highContrast ? textColor : Ui.Muted, Math.Max(1, scale))) {
                        line.DashStyle = DashStyle.Dash;
                        e.Graphics.DrawLine(line, status.Left, status.Top, status.Right, status.Top);
                    }
                } else if (TaskbarVisible.Value || Ghost) {
                    if (Ghost) {
                        status.Inflate(-status.Width / 3, 0);
                        if (Pulse > 0 && Height > 42 * scale) {
                            status.Inflate((int)(status.Width * 0.175f * Pulse), 0);
                            int extra = (int)Math.Round(2 * scale * Pulse);
                            status.Y -= extra; status.Height += extra;
                        }
                    }
                    Color statusColor = highContrast ? textColor : Ghost ? Ui.Accent : Ui.Muted;
                    using (var brush = new SolidBrush(statusColor)) e.Graphics.FillRectangle(brush, status);
                }
                if (Focused && ShowFocusCues) {
                    int inset = Math.Max(3, (int)Math.Ceiling(5 * scale));
                    var focus = Rectangle.Inflate(ClientRectangle, -inset, -inset);
                    if (focus.Width > 0 && focus.Height > 0) ControlPaint.DrawFocusRectangle(e.Graphics, focus, textColor, fill);
                }
            }
        }
        readonly List<DisplayTile> tiles = new List<DisplayTile>();
        readonly Timer pulseTimer = new Timer { Interval = 16 };
        readonly System.Diagnostics.Stopwatch pulseTime = new System.Diagnostics.Stopwatch();
        DisplayTile pulsing;
        internal ToolTip Tips;
        internal Func<Display, DisplayTaskbarStatus> ReadStatus;
        internal List<Display> Displays = new List<Display>();
        internal Settings Settings = new Settings();
        internal Display Selected;
        internal event EventHandler SelectionChanged;
        internal DisplayMap()
        {
            DoubleBuffered = true; Dock = DockStyle.Fill; BackColor = Ui.Card;
            pulseTimer.Tick += delegate {
                long elapsed = pulseTime.ElapsedMilliseconds;
                if (elapsed >= 760 || !Visible || pulsing == null || !pulsing.Selected || !pulsing.Ghost) { StopPulse(); return; }
                float value = Math.Min(1, Math.Min(elapsed, 760 - elapsed) / 180f);
                if (value != pulsing.Pulse) { pulsing.Pulse = value; pulsing.Invalidate(); }
            };
        }
        internal void PreviewGhost()
        {
            StopPulse();
            if (!Visible || !FocusIndicatorNative.AnimationsAllowed()) return;
            pulsing = tiles.Find(t => t.Selected && t.Ghost && t.Height > 42 * t.DeviceDpi / 96);
            if (pulsing != null) { pulseTime.Restart(); pulseTimer.Start(); }
        }
        void StopPulse()
        {
            if (pulsing == null) return;
            pulseTimer.Stop(); pulseTime.Reset();
            pulsing.Pulse = 0; pulsing.Invalidate(); pulsing = null;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { StopPulse(); pulseTimer.Dispose(); }
            base.Dispose(disposing);
        }
        static Color Blend(Color background, Color foreground, float amount)
        {
            return Color.FromArgb((int)Math.Round(background.R + (foreground.R - background.R) * amount),
                (int)Math.Round(background.G + (foreground.G - background.G) * amount),
                (int)Math.Round(background.B + (foreground.B - background.B) * amount));
        }
        static GraphicsPath Rounded(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            float diameter = Math.Max(1, Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height)));
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure(); return path;
        }
        static GraphicsPath Square(RectangleF bounds)
        {
            var path = new GraphicsPath(); path.AddRectangle(bounds); return path;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? Ui.Background : Parent.BackColor);
            if (Width < 3 || Height < 3) return;
            e.Graphics.Clear(Ui.Card);
            if (!SystemInformation.HighContrast) {
                int unit = Math.Max(1, DeviceDpi / 96);
                int spacing = Math.Max(8, (int)Math.Round(16 * DeviceDpi / 96f));
                using (var brush = new SolidBrush(Blend(Ui.Card, Ui.Muted, 0.26f))) {
                    for (int y = spacing / 2; y < Height; y += spacing)
                        for (int x = spacing / 2; x < Width; x += spacing)
                            e.Graphics.FillRectangle(brush, x, y, unit, unit);
                }
            }
            base.OnPaint(e);
        }
        internal static RectangleF MapBounds(Display display, List<Display> displays, Size size)
        {
            if (displays.Count == 0) return RectangleF.Empty;
            int left = displays.Min(d => d.X), top = displays.Min(d => d.Y);
            int width = Math.Max(1, displays.Max(d => d.X + d.Width) - left), height = Math.Max(1, displays.Max(d => d.Y + d.Height) - top);
            float scale = Math.Max(0.001f, Math.Min(Math.Max(1, size.Width - 12) / (float)width, Math.Max(1, size.Height - 12) / (float)height));
            float x = (size.Width - width * scale) / 2, y = (size.Height - height * scale) / 2;
            return new RectangleF(x + (display.X - left) * scale, y + (display.Y - top) * scale,
                Math.Max(1, display.Width * scale - 4), Math.Max(1, display.Height * scale - 4));
        }
        internal static float TileFontSize(int height, int dpi)
        {
            float logicalHeight = height * 96f / Math.Max(1, dpi);
            return logicalHeight < 41 ? 9 : logicalHeight < 57 ? 11 : 15;
        }
        internal static void TileTextBounds(Size tile, int dpi, bool noBar, int numberHeight, Size caption,
            out Rectangle number, out Rectangle label)
        {
            // Single-line GDI measurements with vertical centering can return
            // only the ascent. Reserve the full line height, or omit the label.
            int end = noBar ? tile.Height - 1 : StatusBarBounds(tile, dpi).Top;
            int available = Math.Max(1, end - 1);
            bool details = caption.Width + 6 * dpi / 96 <= tile.Width && numberHeight + caption.Height <= available;
            int start = 1 + Math.Max(0, (available - numberHeight - (details ? caption.Height : 0)) / 2);
            number = new Rectangle(0, start, tile.Width, Math.Min(available, numberHeight));
            label = details ? new Rectangle(0, number.Bottom, tile.Width, caption.Height) : Rectangle.Empty;
        }
        internal static Rectangle StatusBarBounds(Size size, int dpi)
        {
            float logicalHeight = size.Height * 96f / Math.Max(1, dpi);
            int inset = (int)Math.Ceiling(7 * dpi / 96f);
            int barHeight = logicalHeight < 32 ? Math.Max(1, (int)Math.Ceiling(dpi / 96f)) :
                logicalHeight < 52 ? Math.Max(2, (int)Math.Ceiling(2 * dpi / 96f)) : 3;
            int bottom = logicalHeight < 32 ? (int)Math.Ceiling(dpi / 96f) :
                logicalHeight < 52 ? (int)Math.Ceiling(4 * dpi / 96f) : 5;
            return new Rectangle(inset, Math.Max(1, size.Height - bottom - barHeight),
                Math.Max(1, size.Width - inset * 2), barHeight);
        }
        internal void Render(List<Display> displays, Settings settings)
        {
            if (Object.ReferenceEquals(Displays, displays) && tiles.Count == displays.Count) {
                Settings = settings; UpdateTiles(); return;
            }
            // Windows can reuse a display number after a reconnect. Never carry
            // an edit across to a different monitor that inherited that number.
            var previous = Selected;
            Displays = displays; Settings = settings;
            if (previous == null) {
                var targets = displays.Where(d => SetupDisplay.Editable(d, displays));
                Selected = targets.FirstOrDefault(d => SetupDisplay.Mode(d, settings) == SetupBar.Ghost) ?? targets.FirstOrDefault();
            } else {
                Selected = !String.IsNullOrWhiteSpace(previous.Identity) && displays.Count(d => d.Identity == previous.Identity) == 1 ?
                    displays.Find(d => d.Identity == previous.Identity) : null;
            }
            if (Selected == null) Selected = displays.Find(d => d.Primary) ?? displays.FirstOrDefault();
            SuspendLayout();
            StopPulse();
            foreach (var tile in tiles) tile.Dispose();
            tiles.Clear(); Controls.Clear();
            foreach (var display in displays) {
                Display item = display;
                var tile = new DisplayTile { Text = display.Device.Replace(@"\\.\DISPLAY", ""),
                    Tag = display, Font = new Font(Font.FontFamily, 15, FontStyle.Bold), BackColor = Ui.Card,
                    ForeColor = Ui.Text, AccessibleName = settings.DisplayName(display) + (display.Primary ? ", main display" : ""), TabStop = true };
                tile.Click += delegate {
                    Selected = item; UpdateTiles(); PreviewGhost();
                    if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
                };
                tile.Disposed += delegate { tile.Font.Dispose(); };
                tiles.Add(tile); Controls.Add(tile);
            }
            ResumeLayout(); UpdateTiles();
        }
        void UpdateTiles()
        {
            foreach (var tile in tiles) {
                var display = (Display)tile.Tag;
                tile.AccessibleName = "Display " + tile.Text + ", " + Settings.DisplayName(display) + (display.Primary ? ", main display" : "");
                tile.Selected = display == Selected;
                tile.Bounds = Rectangle.Round(MapBounds(display, Displays, ClientSize));
                float fontSize = TileFontSize(tile.Height, tile.DeviceDpi);
                if (Math.Abs(tile.Font.Size - fontSize) > 0.1f) {
                    var previous = tile.Font;
                    tile.Font = new Font(Font.FontFamily, fontSize, FontStyle.Bold);
                    previous.Dispose();
                }
                tile.Invalidate();
            }
            RefreshStatus();
        }
        internal void RefreshStatus()
        {
            foreach (DisplayTile tile in tiles) {
                var display = (Display)tile.Tag;
                var current = ReadStatus == null ? null : ReadStatus(display);
                string caption = current == null ? "Unconfirmed" : current.AppliedMode == SetupBar.Windows ?
                    display.Primary ? "Main" : "Windows" : current.Caption;
                bool ghost = current != null && current.AppliedMode == SetupBar.Ghost;
                string description = current == null ? "Taskbar status unconfirmed." : current.Description;
                bool? visible = current == null ? null : current.Visible;
                if (tile.Caption != caption || tile.TaskbarVisible != visible || tile.Ghost != ghost) {
                    tile.Ghost = ghost;
                    tile.Caption = caption;
                    tile.TaskbarVisible = visible;
                    tile.Invalidate();
                }
                if (tile.AccessibleDescription != description) tile.AccessibleDescription = description;
                string tip = Settings.DisplayName(display) + ". " + description;
                if (Tips != null && Tips.GetToolTip(tile) != tip) Tips.SetToolTip(tile, tip);
            }
        }
        internal void RefreshAppearance() { UpdateTiles(); Invalidate(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); UpdateTiles(); }
        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); UpdateTiles(); Invalidate(); }
    }
}
