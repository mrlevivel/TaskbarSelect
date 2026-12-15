using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed class SetupMap : Control
    {
        sealed class Tile
        {
            internal readonly Display Display;
            internal readonly string Number;
            internal RectangleF Bounds;

            internal Tile(Display display)
            {
                Display = display;
                const string prefix = @"\\.\DISPLAY";
                string device = display.Device ?? "";
                Number = device.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? device.Substring(prefix.Length) : device;
            }

            internal PointF Center { get { return new PointF(Bounds.Left + Bounds.Width / 2, Bounds.Top + Bounds.Height / 2); } }
        }

        const TextFormatFlags CenterText = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        const int PreviewDuration = 4800;
        const int PointerDepartureEnd = 3450;
        const int PreviewFrameInterval = 33;
        readonly List<Tile> tiles;
        readonly Dictionary<Display, SetupDisplay> choices;
        readonly Timer previewTimer;
        readonly Stopwatch previewTime = new Stopwatch();
        bool animatePreview;
        RectangleF arrangement;
        Display selected;
        Tile hovered;

        internal SetupMap(List<Display> displays, Dictionary<Display, SetupDisplay> choices)
        {
            this.choices = choices;
            tiles = displays.Where(d => d.Width > 0 && d.Height > 0).OrderBy(d => d.Y).ThenBy(d => d.X)
                .Select(d => new Tile(d)).ToList();
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Dock = DockStyle.Fill;
            TabStop = tiles.Any(t => Editable(t.Display));
            AccessibleName = "Display layout";
            AccessibleDescription = "Use the arrow keys to select a display and change its taskbar settings.";
            previewTimer = new Timer { Interval = PreviewFrameInterval };
            previewTimer.Tick += delegate {
                if (!Visible || !SelectedIsGhost) { StopPreview(); return; }
                int phase = (int)(previewTime.ElapsedMilliseconds % PreviewDuration);
                previewTimer.Interval = phase >= PointerDepartureEnd
                    ? Math.Max(PreviewFrameInterval, PreviewDuration - phase) : PreviewFrameInterval;
                InvalidatePreviewTile();
            };
            Arrange();
        }

        bool Editable(Display display) { return !display.Primary && choices.ContainsKey(display); }

        internal Display Selected
        {
            get { return selected; }
            set {
                if (selected == value || (value != null && (!Editable(value) || !tiles.Any(t => t.Display == value)))) return;
                StopPreview();
                selected = value;
                Invalidate();
                NotifySelection();
                if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
            }
        }

        internal event EventHandler SelectionChanged;
        internal bool IsPreviewing { get { return previewTime.IsRunning; } }

        bool SelectedIsGhost
        {
            get { return selected != null && ReadBar(selected) == SetupBar.Ghost; }
        }

        internal void PreviewGhost()
        {
            if (Disposing || IsDisposed || !Visible || !SelectedIsGhost || IsPreviewing) return;
            animatePreview = FocusIndicatorNative.AnimationsAllowed();
            previewTime.Restart();
            if (animatePreview) {
                previewTimer.Interval = PreviewFrameInterval;
                previewTimer.Start();
            }
            InvalidatePreviewTile();
        }

        internal void StopPreview()
        {
            if (!IsPreviewing) return;
            previewTimer.Stop();
            previewTime.Reset();
            InvalidatePreviewTile();
        }

        void InvalidatePreviewTile()
        {
            if (Disposing || IsDisposed) return;
            int index = SelectedTileIndex;
            if (index >= 0) Invalidate(Rectangle.Inflate(Rectangle.Ceiling(tiles[index].Bounds), 2, 2));
        }

        float ScaleFactor { get { return DeviceDpi / 96f; } }

        void Arrange()
        {
            if (tiles == null || tiles.Count == 0) return;
            float left = tiles.Min(t => t.Display.X), top = tiles.Min(t => t.Display.Y);
            float width = tiles.Max(t => (float)t.Display.X + t.Display.Width) - left;
            float height = tiles.Max(t => (float)t.Display.Y + t.Display.Height) - top;
            float padding = Math.Min(10 * ScaleFactor, Math.Min(ClientSize.Width, ClientSize.Height) * 0.035f);
            float scale = Math.Min((ClientSize.Width - 2 * padding) / width, (ClientSize.Height - 2 * padding) / height);
            arrangement = new RectangleF((ClientSize.Width - width * scale) / 2, (ClientSize.Height - height * scale) / 2,
                width * scale, height * scale);
            foreach (Tile tile in tiles) {
                Display display = tile.Display;
                var bounds = new RectangleF(arrangement.Left + (display.X - left) * scale,
                    arrangement.Top + (display.Y - top) * scale, display.Width * scale, display.Height * scale);
                float longest = Math.Max(bounds.Width, bounds.Height);
                float gap = longest == 0 ? 0 : Math.Min(3 * ScaleFactor / longest, 0.10f);
                tile.Bounds = RectangleF.Inflate(bounds, -bounds.Width * gap, -bounds.Height * gap);
            }
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Arrange(); Invalidate(); }
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (previewTimer == null) return;
            if (Visible) PreviewGhost(); else StopPreview();
        }
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            AccessibilityNotifyClients(AccessibleEvents.Focus, SelectedTileIndex);
            Invalidate();
        }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnChangeUICues(UICuesEventArgs e) { base.OnChangeUICues(e); if (e.ChangeFocus) Invalidate(); }

        Tile TileAt(Point position)
        {
            Tile active = tiles.Find(t => t.Display == selected);
            if (active != null && active.Bounds.Contains(position)) return active;
            return tiles.FindLast(t => t.Bounds.Contains(position));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Tile tile = TileAt(e.Location);
            SetHovered(tile != null && Editable(tile.Display) ? tile : null);
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHovered(null); }

        void SetHovered(Tile tile)
        {
            if (tile == hovered) return;
            hovered = tile;
            Cursor = tile == null ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Tile tile = TileAt(e.Location);
            if (tile != null && Editable(tile.Display)) {
                Selected = tile.Display;
                Focus();
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData) {
                case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down: case Keys.Home: case Keys.End: return true;
                default: return base.IsInputKey(keyData);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || e.Modifiers != Keys.None) return;
            Tile destination;
            switch (e.KeyCode) {
                case Keys.Home: destination = tiles.Find(t => Editable(t.Display)); break;
                case Keys.End: destination = tiles.FindLast(t => Editable(t.Display)); break;
                case Keys.Left: destination = Neighbor(-1, 0); break;
                case Keys.Right: destination = Neighbor(1, 0); break;
                case Keys.Up: destination = Neighbor(0, -1); break;
                case Keys.Down: destination = Neighbor(0, 1); break;
                default: return;
            }
            e.SuppressKeyPress = true;
            if (destination != null) Selected = destination.Display;
        }

        Tile Neighbor(int horizontal, int vertical)
        {
            Tile current = tiles.Find(t => t.Display == selected);
            if (current == null) return tiles.Find(t => Editable(t.Display));
            Tile nearest = null;
            float nearestDistance = float.MaxValue;
            PointF origin = current.Center;
            foreach (Tile tile in tiles) {
                if (!Editable(tile.Display)) continue;
                float dx = tile.Center.X - origin.X, dy = tile.Center.Y - origin.Y;
                float forward = dx * horizontal + dy * vertical;
                if (forward <= 0) continue;
                float sideways = dx * vertical + dy * horizontal;
                float distance = forward * forward + sideways * sideways * 4;
                if (distance < nearestDistance) { nearest = tile; nearestDistance = distance; }
            }
            return nearest;
        }

        SetupBar? ReadBar(Display display)
        {
            if (display.Primary) return SetupBar.Windows;
            SetupDisplay choice;
            return choices.TryGetValue(display, out choice) ? choice.Choice : (SetupBar?)null;
        }

        static string Caption(Display display, SetupBar? bar)
        {
            if (display.Primary) return "Main";
            switch (bar) {
                case SetupBar.Ghost: return "Ghost Bar";
                case SetupBar.Hidden: return "Hidden";
                case SetupBar.Windows: return "Windows";
                default: return "Locked";
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            bool contrast = SystemInformation.HighContrast;
            graphics.SmoothingMode = contrast ? SmoothingMode.None : SmoothingMode.AntiAlias;
            if (!contrast) DrawGrid(graphics);
            Tile active = null;
            foreach (Tile tile in tiles) {
                if (tile.Display == selected) active = tile;
                else DrawTile(graphics, tile, false, contrast);
            }
            if (active != null) DrawTile(graphics, active, true, contrast);
            else if (Focused && ShowFocusCues && Width > 4 && Height > 4)
                ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(ClientRectangle, -2, -2), Ui.Text, BackColor);
            base.OnPaint(e);
        }

        void DrawGhostPreview(Graphics graphics, RectangleF bounds, float scale, Color ink, Color accent, bool contrast)
        {
            if (scale < 0.13f) return;
            float time = previewTime.ElapsedMilliseconds % PreviewDuration;
            float approach = animatePreview ? Ease(time, 0, 850) : 1;
            float departure = animatePreview ? Ease(time, 2750, PointerDepartureEnd) : 0;
            float lift = animatePreview ? Ease(time, 1040, 1450) * (1 - Ease(time, 2960, PointerDepartureEnd)) : 1;
            float center = bounds.Left + bounds.Width / 2;
            float bottom = bounds.Bottom - Math.Max(1, 2 * ScaleFactor);
            float edgeCue = approach * (1 - departure);
            GraphicsState art = graphics.Save();
            graphics.TranslateTransform(center, bottom);
            graphics.ScaleTransform(scale, scale);
            if (edgeCue > 0) using (var cue = new Pen(Color.FromArgb((int)(235 * edgeCue), accent), 3) {
                StartCap = LineCap.Round, EndCap = LineCap.Round })
                graphics.DrawLine(cue, -24, -1.5f, 24, -1.5f);
            if (lift > 0) SetupScene.DrawGhostApps(graphics, 0, 5 - 51 * lift, accent, ink, contrast);
            graphics.Restore(art);

            // Point down toward the trigger so even a small tile can show the
            // pointer touching the edge without its tail crossing onto another display.
            if (!animatePreview || time >= PointerDepartureEnd) return;
            float pointerScale = Math.Min(0.9f * ScaleFactor, scale * 1.8f);
            float pointerX = center + bounds.Width * (0.30f * (1 - approach) + 0.30f * departure);
            float pointerY = bottom - bounds.Height * 0.37f * (1 - approach + departure);
            GraphicsState pointer = graphics.Save();
            graphics.TranslateTransform(pointerX, pointerY);
            graphics.ScaleTransform(pointerScale, -pointerScale);
            SetupScene.DrawPointer(graphics, 0, 0);
            graphics.Restore(pointer);
        }

        static float Ease(float time, float start, float end)
        {
            float progress = Math.Max(0, Math.Min(1, (time - start) / (end - start)));
            return progress * progress * (3 - 2 * progress);
        }

        void DrawGrid(Graphics graphics)
        {
            if (arrangement.Width < 1 || arrangement.Height < 1) return;
            float pitch = 15 * ScaleFactor;
            float diameter = Math.Max(1, 1.4f * ScaleFactor);
            RectangleF field = RectangleF.Intersect(ClientRectangle, RectangleF.Inflate(arrangement, 2 * pitch, pitch));
            using (var subtle = new SolidBrush(Color.FromArgb(Ui.Dark ? 17 : 22, Ui.Muted)))
            using (var faint = new SolidBrush(Color.FromArgb(Ui.Dark ? 8 : 10, Ui.Muted))) {
                for (float x = field.Left + pitch / 2; x < field.Right; x += pitch)
                    for (float y = field.Top + pitch / 2; y < field.Bottom; y += pitch)
                        graphics.FillEllipse(arrangement.Contains(x, y) ? subtle : faint, x, y, diameter, diameter);
            }
        }

        void DrawTile(Graphics graphics, Tile tile, bool active, bool contrast)
        {
            RectangleF bounds = tile.Bounds;
            if (bounds.Width < 2 || bounds.Height < 2) return;
            float dpi = ScaleFactor;
            Color mint = Ui.Dark ? Color.FromArgb(146, 233, 190) : Color.FromArgb(11, 105, 66);
            Color surface = tile == hovered ? Ui.Hover : Ui.Surface;
            Color fill = contrast ? (active ? SystemColors.Highlight : SystemColors.Window) : active ?
                (Ui.Dark ? Color.FromArgb(33, 68, 56) : Color.FromArgb(223, 246, 232)) :
                Blend(surface, Ui.Dark ? Color.FromArgb(103, 137, 169) : Color.FromArgb(205, 222, 239), 0.13f);
            Color text = contrast ? (active ? SystemColors.HighlightText : SystemColors.WindowText) : active ? mint : Ui.Text;
            Color secondary = active || contrast ? text : Ui.Muted;
            Color edge = contrast ? SystemColors.WindowText : active ? mint : Blend(Ui.Line, Ui.Muted, 0.21f);
            SetupBar? bar = ReadBar(tile.Display);
            bool ghost = bar == SetupBar.Ghost, windows = bar == SetupBar.Windows;
            float ghostHeight = Math.Max(bounds.Height * .34f, Math.Min(21 * dpi, bounds.Height * .44f));
            float ghostScale = Math.Min(0.82f * dpi, Math.Min(bounds.Width * 0.90f / 146, ghostHeight / 50));
            float barHeight = ghost ? 50 * ghostScale : windows ? Math.Min(14 * dpi, bounds.Height * 0.13f) : 0;

            using (var shape = Rounded(bounds, contrast ? 0 : 6 * dpi)) {
                if (contrast) {
                    using (var brush = new SolidBrush(fill)) graphics.FillPath(brush, shape);
                } else {
                    using (var shade = new LinearGradientBrush(bounds, fill, Blend(fill, Ui.Background, 0.38f), 45f))
                        graphics.FillPath(shade, shape);
                }
                GraphicsState clip = graphics.Save();
                graphics.SetClip(shape, CombineMode.Intersect);
                if (!contrast) {
                    using (var glint = new SolidBrush(Color.FromArgb(Ui.Dark ? 8 : 90, Color.White)))
                        graphics.FillEllipse(glint, bounds.Left - bounds.Width * 0.13f, bounds.Top + bounds.Height * 0.40f,
                            bounds.Width * 1.40f, bounds.Height * 1.15f);
                }
                if (windows && bounds.Width >= 10 * dpi && barHeight >= 2)
                    DrawWindowsBar(graphics, bounds, barHeight, contrast, text);
                if (ghost && active && IsPreviewing) DrawGhostPreview(graphics, bounds, ghostScale, text, contrast ? text : mint, contrast);
                graphics.Restore(clip);
                using (var border = new Pen(edge, Math.Max(1, (active ? 1.8f : 1) * dpi))) graphics.DrawPath(border, shape);
            }
            DrawCaption(graphics, tile, text, secondary, Caption(tile.Display, bar), barHeight, dpi, ghost);
            if (active && Focused && ShowFocusCues) {
                int inset = (int)Math.Ceiling(4 * dpi);
                Rectangle focus = Rectangle.Inflate(Rectangle.Round(bounds), -inset, -inset);
                if (focus.Width > 0 && focus.Height > 0) ControlPaint.DrawFocusRectangle(graphics, focus, text, fill);
            }
        }

        void DrawCaption(Graphics graphics, Tile tile, Color text, Color secondary, string caption, float barHeight, float dpi, bool ghost)
        {
            RectangleF bounds = tile.Bounds;
            if (bounds.Width < 10 * dpi || bounds.Height < 12 * dpi) return;
            float contentHeight = bounds.Height - barHeight;
            float sizingHeight = ghost ? contentHeight : bounds.Height;
            bool hasCaption = sizingHeight >= (ghost ? 30 : 36) * dpi && bounds.Width >= 57 * dpi;
            float numberSize = Math.Min(29 * dpi, Math.Min(sizingHeight * (hasCaption ? 0.40f : 0.52f), bounds.Width * 0.42f));
            float labelSize = Math.Min(12 * dpi, sizingHeight * 0.29f);
            float numberHeight = numberSize * 1.15f;
            float labelHeight = hasCaption ? labelSize * 1.18f : 0;
            float top = bounds.Top + (contentHeight - numberHeight - labelHeight) / 2;
            float inset = Math.Min(4 * dpi, bounds.Width * 0.08f);
            var number = Rectangle.Round(new RectangleF(bounds.Left + inset, top, bounds.Width - inset * 2, numberHeight));
            using (var font = new Font(Font.FontFamily, numberSize, FontStyle.Bold, GraphicsUnit.Pixel))
                TextRenderer.DrawText(graphics, tile.Number, font, number, text, CenterText);
            if (!hasCaption) return;

            var label = Rectangle.Round(new RectangleF(bounds.Left + inset, top + numberHeight, bounds.Width - inset * 2, labelHeight));
            using (var font = new Font(Font.FontFamily, labelSize, FontStyle.Bold, GraphicsUnit.Pixel)) {
                if (tile.Display.Primary) {
                    Size labelText = TextRenderer.MeasureText(graphics, caption, font, Size.Empty, CenterText);
                    int lockSpace = (int)Math.Ceiling(13 * dpi);
                    if (labelText.Width + lockSpace <= label.Width) {
                        float x = label.Left + (label.Width - labelText.Width - lockSpace) / 2f;
                        DrawLock(graphics, x - 2 * dpi, label.Top + (label.Height - 10 * dpi) / 2, dpi, secondary);
                        label.X += lockSpace;
                        label.Width -= lockSpace;
                    }
                }
                TextRenderer.DrawText(graphics, caption, font, label, secondary, CenterText);
            }
        }

        static void DrawLock(Graphics graphics, float x, float y, float dpi, Color color)
        {
            using (var pen = new Pen(color, Math.Max(1, 0.9f * dpi))) {
                graphics.DrawArc(pen, x + 1.5f * dpi, y, 5 * dpi, 7 * dpi, 180, 180);
                graphics.DrawRectangle(pen, x, y + 4 * dpi, 8 * dpi, 6 * dpi);
                graphics.DrawLine(pen, x + 4 * dpi, y + 6 * dpi, x + 4 * dpi, y + 8 * dpi);
            }
        }

        void DrawWindowsBar(Graphics graphics, RectangleF tile, float height, bool contrast, Color text)
        {
            float y = tile.Bottom - height;
            var bar = new RectangleF(tile.Left, y, tile.Width, height);
            Color background = contrast ? text : Ui.Dark ? Color.FromArgb(20, 35, 48) : Color.FromArgb(205, 221, 234);
            using (var fill = new SolidBrush(background)) graphics.FillRectangle(fill, bar);
            if (contrast) return;
            float icon = Math.Min(height * 0.56f, tile.Width / 8);
            if (icon < 1) return;
            float gap = icon * 0.38f;
            float x = tile.Left + (tile.Width - 3 * icon - 2 * gap) / 2;
            using (var pixel = new SolidBrush(Color.FromArgb(106, 184, 238))) {
                float middle = y + (height - icon) / 2;
                graphics.FillRectangle(pixel, x, middle, icon, icon);
                pixel.Color = Color.FromArgb(243, 203, 98);
                graphics.FillRectangle(pixel, x + icon + gap, middle, icon, icon);
                pixel.Color = Color.FromArgb(126, 224, 177);
                graphics.FillRectangle(pixel, x + 2 * (icon + gap), middle, icon, icon);
            }
        }

        static Color Blend(Color background, Color foreground, float fraction)
        {
            return Color.FromArgb((int)(background.R + (foreground.R - background.R) * fraction),
                (int)(background.G + (foreground.G - background.G) * fraction),
                (int)(background.B + (foreground.B - background.B) * fraction));
        }

        static GraphicsPath Rounded(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            float diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            if (diameter < 2) path.AddRectangle(bounds);
            else {
                path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
                path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
                path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
                path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
                path.CloseFigure();
            }
            return path;
        }

        int SelectedTileIndex { get { return tiles.FindIndex(tile => tile.Display == selected); } }

        void NotifySelection()
        {
            if (!IsHandleCreated) return;
            int index = SelectedTileIndex;
            if (index >= 0) AccessibilityNotifyClients(AccessibleEvents.Selection, index);
            if (Focused) AccessibilityNotifyClients(AccessibleEvents.Focus, index);
        }

        protected override AccessibleObject CreateAccessibilityInstance() { return new MapAccessible(this); }

        sealed class MapAccessible : ControlAccessibleObject
        {
            readonly SetupMap owner;
            readonly List<TileAccessible> children;

            internal MapAccessible(SetupMap owner) : base(owner)
            {
                this.owner = owner;
                children = owner.tiles.Select(tile => new TileAccessible(owner, this, tile)).ToList();
            }

            public override AccessibleRole Role { get { return AccessibleRole.List; } }
            public override int GetChildCount() { return children.Count; }
            public override AccessibleObject GetChild(int index) { return index >= 0 && index < GetChildCount() ? children[index] : null; }
            public override AccessibleObject GetSelected() { return children.Find(child => child.Display == owner.selected); }
            public override AccessibleObject GetFocused() { return owner.Focused ? GetSelected() ?? this : null; }
            public override AccessibleObject HitTest(int x, int y)
            {
                if (!Bounds.Contains(x, y)) return null;
                Tile tile = owner.TileAt(owner.PointToClient(new Point(x, y)));
                return tile == null ? this : GetChild(owner.tiles.IndexOf(tile));
            }
        }

        sealed class TileAccessible : AccessibleObject
        {
            readonly SetupMap owner;
            readonly AccessibleObject parent;
            readonly Tile tile;

            internal TileAccessible(SetupMap owner, AccessibleObject parent, Tile tile)
            { this.owner = owner; this.parent = parent; this.tile = tile; }

            internal Display Display { get { return tile.Display; } }
            public override AccessibleObject Parent { get { return parent; } }
            public override AccessibleRole Role { get { return AccessibleRole.ListItem; } }
            public override string Name {
                get {
                    string number = String.IsNullOrEmpty(tile.Number) ? "Display" : "Display " + tile.Number;
                    return String.IsNullOrEmpty(Display.Name) ? number : number + ", " + Display.Name;
                }
                set { }
            }
            public override string Value { get { return Caption(Display, owner.ReadBar(Display)); } }
            public override string Description { get { return Display.Primary ? "Main display. The Windows taskbar stays visible." :
                owner.Editable(Display) ? Value : "Taskbar settings are unavailable for this display."; } }
            public override string DefaultAction { get { return owner.Editable(Display) ? "Select display" : null; } }
            public override Rectangle Bounds { get { return owner.IsHandleCreated ? owner.RectangleToScreen(Rectangle.Round(tile.Bounds)) : Rectangle.Empty; } }
            public override AccessibleStates State {
                get {
                    AccessibleStates state = owner.Visible ? AccessibleStates.None : AccessibleStates.Invisible;
                    if (!owner.Enabled || !owner.Editable(Display)) return state | AccessibleStates.Unavailable;
                    state |= AccessibleStates.Selectable | AccessibleStates.Focusable;
                    if (Display == owner.selected) state |= AccessibleStates.Selected | (owner.Focused ? AccessibleStates.Focused : AccessibleStates.None);
                    return state;
                }
            }

            public override void DoDefaultAction() { Select(AccessibleSelection.TakeFocus | AccessibleSelection.TakeSelection); }
            public override void Select(AccessibleSelection flags)
            {
                if (!owner.Enabled || !owner.Visible || !owner.Editable(Display)) return;
                if ((flags & (AccessibleSelection.TakeSelection | AccessibleSelection.TakeFocus)) != 0) owner.Selected = Display;
                if ((flags & AccessibleSelection.TakeFocus) != 0) owner.Focus();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                StopPreview();
                previewTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
