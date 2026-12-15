using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TaskbarSelect
{
    // Keep picker coordinates independent of rounded RGB. A hue remains
    // selectable even at black, white and every shade of gray in between.
    internal struct AccentHsv
    {
        internal readonly double Hue, Saturation, Value;
        internal AccentHsv(double hue, double saturation, double value)
        { Hue = Clamp(hue); Saturation = Clamp(saturation); Value = Clamp(value); }

        static double Clamp(double n) { return Math.Max(0, Math.Min(1, n)); }

        internal AccentHsv FromColor(Color color)
        {
            int high = Math.Max(color.R, Math.Max(color.G, color.B));
            int low = Math.Min(color.R, Math.Min(color.G, color.B));
            return new AccentHsv(high == low ? Hue : color.GetHue() / 360.0,
                high == 0 ? Saturation : (high - low) / (double)high, high / 255.0);
        }
        int Channel(double position)
        {
            double t = Math.Abs((Hue * 6 + position) % 6 - 3) - 1;
            return (int)(255 * Value * (1 - Saturation * (1 - Clamp(t))) + .5);
        }
        internal Color Rgb { get { return Color.FromArgb(Channel(0), Channel(4), Channel(2)); } }
        internal Color PureHue { get { return new AccentHsv(Hue, 1, 1).Rgb; } }
    }

    // Two native tab stops share the same color. All painting is local to
    // the editor, including mouse capture for dragging past the edges.
    internal sealed class AccentPicker : Control
    {
        readonly bool hue;
        AccentHsv color;
        bool dragging;
        int dpi = 96;
        internal event Action<AccentHsv> Edited;
        internal AccentPicker(bool hue)
        {
            this.hue = hue;
            AccessibleName = hue ? "Hue" : "Saturation and brightness";
            AccessibleRole = AccessibleRole.Slider;
            AccessibleDescription = (hue ? "Use arrows to change hue." :
                "Left and right adjust saturation. Up and down adjust brightness.") +
                " Hold Shift for larger steps. Press Enter to apply or Escape to cancel.";
            Cursor = hue ? Cursors.Hand : Cursors.Cross;
            TabStop = true;
            SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        internal void SetColor(AccentHsv value)
        {
            bool changed = color.Hue != value.Hue || (!hue &&
                (color.Saturation != value.Saturation || color.Value != value.Value));
            color = value;
            if (!changed) return;
            Invalidate();
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        }
        sealed class PickerInfo : ControlAccessibleObject
        {
            readonly AccentPicker picker;
            internal PickerInfo(AccentPicker owner) : base(owner) { picker = owner; }
            public override string Value
            {
                get {
                    var hsv = picker.color;
                    return picker.hue ? Math.Round(hsv.Hue * 360) + " degrees" :
                        String.Format("{0:P0} saturation, {1:P0} brightness", hsv.Saturation, hsv.Value);
                }
            }
        }
        protected override AccessibleObject CreateAccessibilityInstance() { return new PickerInfo(this); }
        internal void SetScale(int value) { dpi = value; Invalidate(); }
        int D(int n) { return Ui.Pixels(n, dpi); }
        internal Rectangle Track
        {
            get {
                int pad = D(3), h = hue ? D(12) : Height - pad * 2;
                return new Rectangle(pad, (Height - h) / 2, Math.Max(2, Width - 2 * pad), Math.Max(2, h));
            }
        }
        void Pick(Point point)
        {
            var bounds = Track;
            double x = (point.X - bounds.Left) / (bounds.Width - 1.0);
            double y = (bounds.Bottom - 1 - point.Y) / (bounds.Height - 1.0);
            if (Edited != null) Edited(hue ? new AccentHsv(x, color.Saturation, color.Value) : new AccentHsv(color.Hue, x, y));
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus(); Capture = dragging = true; Pick(e.Location);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        { base.OnMouseMove(e); if (dragging && Capture && (e.Button & MouseButtons.Left) != 0) Pick(e.Location); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging && e.Button == MouseButtons.Left) { dragging = false; Capture = false; Pick(e.Location); }
            base.OnMouseUp(e);
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        { if (!Capture) dragging = false; base.OnMouseCaptureChanged(e); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override bool IsInputKey(Keys keyData)
        {
            var k = keyData & Keys.KeyCode;
            if ((keyData & (Keys.Control | Keys.Alt)) == 0 && k >= Keys.Left && k <= Keys.Down) return true;
            return base.IsInputKey(keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Alt || e.Control || e.Handled) return;
            int x = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : 0;
            int y = e.KeyCode == Keys.Down ? -1 : e.KeyCode == Keys.Up ? 1 : 0;
            if (x == 0 && y == 0) return;
            e.SuppressKeyPress = true;
            double step = e.Shift ? 10 : 1;
            if (Edited != null) Edited(hue ? new AccentHsv(color.Hue + (x + y) * step / 360, color.Saturation, color.Value) :
                new AccentHsv(color.Hue, color.Saturation + x * step / 100, color.Value + y * step / 100));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Ui.Card);
            if (Width < D(20) || Height < D(18)) return;
            var r = Track;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = NativeChrome.Rounded(r, D(6)))
            using (var horizontal = new LinearGradientBrush(r, Color.White, color.PureHue, 0f)) {
                horizontal.WrapMode = WrapMode.TileFlipXY;
                if (hue) horizontal.InterpolationColors = new ColorBlend {
                    Colors = new[] { Color.Red, Color.Yellow, Color.Lime, Color.Cyan, Color.Blue, Color.Magenta, Color.Red },
                    Positions = new[] { 0f, 1f/6, 2f/6, .5f, 4f/6, 5f/6, 1f }
                };
                g.FillPath(horizontal, shape);
                if (!hue) using (var shade = new LinearGradientBrush(r, Color.FromArgb(0, Color.Black), Color.Black, 90f)) {
                    shade.WrapMode = WrapMode.TileFlipXY;
                    g.FillPath(shade, shape);
                }
            }
            int radius = D(hue ? 8 : 7);
            int x = r.X + (int)Math.Round((r.Width - 1) * (hue ? color.Hue : color.Saturation));
            int y = hue ? Height / 2 : r.Y + (int)Math.Round((r.Height - 1) * (1 - color.Value));
            x = Math.Max(radius + D(1), Math.Min(Width - radius - D(1), x));
            y = Math.Max(radius + D(1), Math.Min(Height - radius - D(1), y));
            var dot = new Rectangle(x - radius, y - radius, radius * 2, radius * 2);
            using (var fill = new SolidBrush(hue ? color.PureHue : color.Rgb))
            using (var shadow = new Pen(Color.FromArgb(180, Color.Black), D(1)))
            using (var ring = new Pen(Color.White, D(2))) {
                g.FillEllipse(fill, dot);
                g.DrawEllipse(shadow, dot);
                g.DrawEllipse(ring, Rectangle.Inflate(dot, -D(1), -D(1)));
            }
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -1, -1), Ui.Text, Ui.Card);
        }
    }
}
