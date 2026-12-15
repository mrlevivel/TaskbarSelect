using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TaskbarSelect
{
    // The native spinner owns the value, legal range and keyboard increment.
    // A drag can change the illustration many times, but commits at most once.
    internal sealed class SensitivityRow : Panel
    {
        readonly Label title, units;
        readonly Control info;
        readonly FieldFrame frame;
        internal readonly NumericUpDown Input;
        internal readonly SensitivitySlider Slider;
        internal event Action Committed;
        int dpi = 96;

        internal SensitivityRow(string label, string unit, Control marker, NumericUpDown input)
        {
            TabStop = false;
            Dock = DockStyle.Fill;
            Input = input;
            title = Ui.Label(label);
            units = Ui.Label(unit);
            title.Dock = units.Dock = DockStyle.None;
            info = marker;
            frame = new FieldFrame(input) { TabIndex = 1 };
            Slider = new SensitivitySlider(input) { TabIndex = 0, AccessibleDescription = info.AccessibleDescription };
            Controls.AddRange(new Control[] { title, info, Slider, frame, units });
            Input.ValueChanged += delegate {
                Slider.Synchronize();
                if (!Slider.Dragging) Commit();
            };
            Slider.Committed += Commit;
        }

        void Commit() { if (Committed != null) Committed(); }
        internal void RefreshColors() { units.ForeColor = Ui.Muted; }
        int D(int n) { return Ui.Pixels(n, dpi); }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            dpi = Math.Max(1, (int)Math.Round(dpi * factor.Width));
            base.ScaleControl(factor, specified);
        }
        internal int RowHeight(int width)
        {
            int input = Input.PreferredSize.Height + frame.Padding.Vertical + D(6);
            return Math.Max(D(42), input) + (Stacked(width) ? Math.Max(D(24), Font.Height + D(6)) : 0);
        }
        bool Stacked(int width) { return width < TitleWidth + FieldWidth + D(136); }
        int FieldWidth { get { return Math.Max(D(80), TextRenderer.MeasureText("1500", Input.Font).Width + D(45)); } }
        int TitleWidth { get { return TextRenderer.MeasureText("Activation height", Font).Width + D(28); } }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Slider == null || Width < D(100)) return;
            int head = Stacked(Width) ? Math.Max(D(24), Font.Height + D(6)) : 0;
            int mid = head + (Height - head) / 2, labelHeight = head == 0 ? Height : head;
            int labelWidth = TextRenderer.MeasureText(title.Text, Font).Width;
            title.SetBounds(0, 0, labelWidth, labelHeight);
            info.SetBounds(labelWidth, (labelHeight - D(22)) / 2, D(21), D(22));
            int box = Math.Max(D(32), Input.PreferredSize.Height + frame.Padding.Vertical + D(2));
            units.SetBounds(Width - D(27), head, D(27), Height - head);
            frame.SetBounds(units.Left - D(5) - FieldWidth, mid - box / 2, FieldWidth, box);
            int left = head == 0 ? TitleWidth : 0;
            Slider.SetBounds(left, head, Math.Max(1, frame.Left - left - D(9)), Height - head);
        }
    }

    internal sealed class SensitivitySlider : Control
    {
        readonly NumericUpDown input;
        int original, originX, grabOffset;
        internal int Current { get; private set; }
        internal void Synchronize()
        {
            Current = (int)input.Value;
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            Invalidate();
        }
        internal bool Dragging { get; private set; }
        internal event Action Committed;
        internal SensitivitySlider(NumericUpDown input)
        {
            this.input = input;
            Current = (int)input.Value;
            AccessibleRole = AccessibleRole.Slider;
            AccessibleName = input.AccessibleName + " slider";
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.AllPaintingInWmPaint, true);
            TabStop = true;
            Cursor = Cursors.Hand;
        }
        int Radius { get { return Math.Max(7, (9 * DeviceDpi + 48) / 96); } }
        int Travel { get { return Math.Max(1, Width - 2 * (Radius + 2)); } }
        int ThumbX
        {
            get { return Radius + 2 + (int)Math.Round(Travel * (Current - input.Minimum) / (input.Maximum - input.Minimum)); }
        }
        void MoveThumb(int x)
        {
            // More values than pixels. Grabbing an existing thumb without moving
            // it must not quantize a precisely typed measurement to a nearby one.
            if (x == originX) { input.Value = original; return; }
            double fraction = Math.Max(0, Math.Min(1, (x - grabOffset - Radius - 2) / (double)Travel));
            input.Value = input.Minimum + (int)Math.Round(fraction * (double)(input.Maximum - input.Minimum));
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || Dragging || !Focus()) return;
            original = Current;
            originX = Math.Abs(e.X - ThumbX) <= Radius ? e.X : Int32.MinValue;
            grabOffset = originX == e.X ? e.X - ThumbX : 0;
            Capture = true;
            if (!Capture) return;
            Dragging = true;
            MoveThumb(e.X);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Dragging) MoveThumb(e.X);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (Dragging && e.Button == MouseButtons.Left) {
                MoveThumb(e.X);
                Dragging = false;
                Capture = false;
                if (input.Value != original && Committed != null) Committed();
            }
            base.OnMouseUp(e);
        }
        internal void CancelDrag()
        {
            if (!Dragging) return;
            input.Value = original;
            Dragging = false;
            Capture = false;
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture) CancelDrag();
            base.OnMouseCaptureChanged(e);
        }
        protected override void OnLostFocus(EventArgs e) { CancelDrag(); base.OnLostFocus(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override bool IsInputKey(Keys key)
        {
            switch (key) {
                case Keys.Escape: return Dragging;
                case Keys.Left: case Keys.Down: case Keys.Right: case Keys.Up:
                case Keys.Home: case Keys.End: case Keys.PageUp: case Keys.PageDown: return true;
            }
            return base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Modifiers != Keys.None) return;
            if (Dragging) {
                if (e.KeyCode == Keys.Escape) { CancelDrag(); e.SuppressKeyPress = true; }
                return;
            }
            decimal value = input.Value;
            switch (e.KeyCode) {
                case Keys.Left: case Keys.Down: value--; break;
                case Keys.Right: case Keys.Up: value++; break;
                case Keys.Home: value = input.Minimum; break;
                case Keys.End: value = input.Maximum; break;
                case Keys.PageUp: value += input.Increment; break;
                case Keys.PageDown: value -= input.Increment; break;
                default: return;
            }
            e.SuppressKeyPress = true;
            input.Value = Math.Max(input.Minimum, Math.Min(input.Maximum, value));
        }
        protected override AccessibleObject CreateAccessibilityInstance() { return new ValueInfo(this); }
        sealed class ValueInfo : ControlAccessibleObject
        {
            readonly SensitivitySlider slider;
            internal ValueInfo(SensitivitySlider owner) : base(owner) { slider = owner; }
            public override string Value { get { return slider.Current.ToString(); } }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            int r = Radius, left = r + 2, y = Height / 2;
            // Reading NumericUpDown.Value in paint can commit partially typed text.
            int x = ThumbX;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var track = new Pen(SystemInformation.HighContrast ? Ui.Line : Color.FromArgb(118, Ui.Muted), r * .44f))
            using (var fill = new SolidBrush(Ui.Card))
            using (var border = new Pen(Ui.Muted))
            using (var thumb = new SolidBrush(Ui.Accent)) {
                track.StartCap = track.EndCap = LineCap.Round;
                g.DrawLine(track, left, y, left + Travel, y);
                track.Color = Ui.Accent;
                g.DrawLine(track, left, y, x, y);
                g.FillEllipse(fill, x - r, y - r, r * 2, r * 2);
                g.DrawEllipse(border, x - r, y - r, r * 2, r * 2);
                float t = r * (Dragging ? .76f : .60f);
                g.FillEllipse(thumb, x - t, y - t, t * 2, t * 2);
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle, Ui.Text, BackColor);
        }
    }
}
