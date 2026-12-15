using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TaskbarSelect
{
    // These buttons only control the sample. Moving over one gives a
    // temporary comparison, clicking it keeps that treatment in front.
    internal sealed class AccentPair : Panel
    {
        internal readonly Button FocusButton = new SampleButton("Focused");
        internal readonly Button HoverButton = new SampleButton("Thumbnail hover");
        int dpi = 96;
        Button chosen, over;
        internal event Action Changed;
        internal bool ShowHover { get { return (over ?? chosen) == HoverButton; } }
        internal AccentPair()
        {
            TabStop = false; AccessibleName = "Preview frame color"; AccessibleRole = AccessibleRole.Grouping;
            Controls.AddRange(new Control[] { FocusButton, HoverButton });
            chosen = FocusButton;
            foreach (var item in new[] { FocusButton, HoverButton }) {
                item.MouseEnter += delegate { over = item; RefreshButtons(); };
                item.MouseLeave += delegate { over = null; RefreshButtons(); };
                item.Click += delegate { chosen = item; over = null; RefreshButtons(); };
            }
        }
        internal void ResetView()
        {
            chosen = FocusButton; over = null; RefreshButtons();
        }
        void RefreshButtons()
        {
            if (Changed != null) Changed();
        }
        internal void SetColor(string value, bool hover)
        {
            ((SampleButton)FocusButton).SetColor(FocusAppearance.Accent(value, Ui.Dark), !hover, dpi);
            ((SampleButton)HoverButton).SetColor(FocusAppearance.Hover(value, Ui.Dark), hover, dpi);
        }
        int D(int n) { return Ui.Pixels(n, dpi); }
        internal void Arrange(int x, int y, int width, int height, int scale)
        {
            dpi = scale;
            SetBounds(x, y, width, height);
            int gap = D(7);
            int left = Math.Max(1, Math.Min((width - gap) / 2,
                Math.Max((width - gap) * 40 / 100, width - gap - TextRenderer.MeasureText(HoverButton.Text, Font).Width - D(49))));
            FocusButton.SetBounds(0, 0, left, height);
            HoverButton.SetBounds(left + gap, 0, Math.Max(1, width - left - gap), height);
        }
        sealed class SampleButton : Button
        {
            Color swatch;
            bool current;
            int dpi = 96;
            internal SampleButton(string text)
            {
                Text = text; AccessibleName = text;
                AccessibleDescription = "Preview this color on the front sample window.";
                FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Cursor = Cursors.Hand;
            }
            internal void SetColor(Color value, bool active, int scale)
            {
                if (swatch == value && current == active && dpi == scale) return;
                swatch = value; current = active; dpi = scale;
                AccessibleName = Text + " " + AccentColors.Hex(value.ToArgb()) + (active ? ", in front" : "");
                Invalidate();
            }
            int D(int n) { return Ui.Pixels(n, dpi); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Ui.Card);
                if (Width < D(26) || Height < D(12)) return;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                bool high = SystemInformation.HighContrast;
                Color edge = high ? Ui.Text : swatch;
                Color face = current ? (high ? SystemColors.Highlight : AccentColors.Mix(Ui.Surface, edge, .12)) : Ui.Surface;
                Color ink = !Enabled ? Ui.Muted : current && high ? SystemColors.HighlightText : Ui.Text;
                using (var path = NativeChrome.Rounded(new Rectangle(1, 1, Width - 2, Height - 2), D(5)))
                using (var fill = new SolidBrush(face))
                using (var pen = new Pen(current && Enabled ? edge : Ui.Line)) {
                    g.FillPath(fill, path); g.DrawPath(pen, path);
                }
                int dot = D(11), gap = D(7);
                const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
                    TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
                int text = TextRenderer.MeasureText(Text, Font, Size.Empty, flags & ~TextFormatFlags.EndEllipsis).Width;
                int start = Math.Max(D(5), (Width - text - gap - dot) / 2);
                using (var brush = new SolidBrush(swatch))
                    g.FillEllipse(brush, start, (Height - dot) / 2, dot, dot);
                int left = start + dot + gap;
                TextRenderer.DrawText(g, Text, Font, new Rectangle(left, 0, Math.Max(1, Width - left - D(3)), Height), ink, flags);
                if (current && Enabled) using (var line = new Pen(edge, D(2)))
                    g.DrawLine(line, Width / 3, Height - D(2), Width * 2 / 3, Height - D(2));
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -D(4), -D(4)), ink, face);
            }
        }
    }

    // An action beside the named radio buttons. Opening it never selects a
    // color, starts an undo entry, or writes a setting.
    internal sealed class CustomAccentButton : Button
    {
        int dpi = 96;
        bool hot;
        string selected;
        internal CustomAccentButton()
        {
            AccessibleName = "Custom color";
            AccessibleDescription = "Choose a color or enter a hex value.";
            AutoSize = false; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        internal void ShowSelection(string color)
        {
            if (selected == color) return;
            selected = color;
            AccessibleName = color == null ? "Custom color" : "Custom color, selected " + color;
            Invalidate();
        }
        protected override void OnMouseEnter(EventArgs e) { hot = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        { dpi = Math.Max(1, (int)Math.Round(dpi * factor.Width)); base.ScaleControl(factor, specified); }
        int D(int n) { return Ui.Pixels(n, dpi); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent == null ? Ui.Card : Parent.BackColor);
            int side = Math.Min(D(28), Math.Min(Width, Height) - D(10));
            if (side < D(5)) return;
            var r = new Rectangle((Width - side) / 2, (Height - side) / 2, side, side);
            bool active = selected != null;
            Color fill = !active || SystemInformation.HighContrast ? (hot ? Ui.Hover : Ui.Surface) :
                FocusAppearance.Accent(selected, Ui.Dark);
            Color ink = active && !SystemInformation.HighContrast ?
                (AccentColors.Luminance(fill) > .18 ? Color.Black : Color.White) : Ui.Text;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = NativeChrome.Rounded(r, D(5)))
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(Ui.Muted, D(1)) { DashStyle = DashStyle.Dash }) {
                g.FillPath(brush, path);
                if (!active) g.DrawPath(pen, path);
            }
            if (active || hot) {
                using (var path = NativeChrome.Rounded(Rectangle.Inflate(r, D(3), D(3)), D(7)))
                using (var pen = new Pen(active ? Ui.Text : Ui.Muted, active ? D(2) : D(1))) g.DrawPath(pen, path);
            }
            int x = Width / 2, y = Height / 2, arm = side / 5;
            using (var pen = new Pen(ink, D(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
                g.DrawLine(pen, x - arm, y, x + arm, y);
                g.DrawLine(pen, x, y - arm, x, y + arm);
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -1, -1), Ui.Text, Ui.Card);
        }
    }

    // Only this small editor has draft state. The surrounding Appearance
    // page can repaint the sample without touching live desktop settings.
    internal sealed class CustomAccentEditor : Panel
    {
        internal readonly TextBox Hex = new TextBox { BorderStyle = BorderStyle.None, AccessibleName = "Hex color",
            AccessibleDescription = "Six hex digits, with or without #. Press Enter to apply or Escape to cancel.",
            CharacterCasing = CharacterCasing.Upper, TextAlign = HorizontalAlignment.Center };
        internal readonly Button Apply, Cancel;
        internal readonly AccentPicker Field = new AccentPicker(false), Hue = new AccentPicker(true);
        readonly FieldFrame hexFrame;
        readonly Label label = new SectionHeader("Custom color") { Dock = DockStyle.None };
        AccentHsv hsv;
        bool fromPointer;
        internal string Draft { get; private set; }
        internal string PreviewColor { get; private set; }
        internal event Action PreviewChanged, Canceled;
        internal event Action<string> Applied;
        internal CustomAccentEditor()
        {
            TabStop = false; AccessibleName = "Custom accent color";
            Field.TabIndex = 0; Hue.TabIndex = 1;
            hexFrame = new FieldFrame(Hex) { TabIndex = 2 };
            Cancel = Ui.Button("Cancel", null, delegate { CloseEditor(); });
            Apply = Ui.Button("Apply", null, delegate { Commit(); });
            Apply.AccessibleName = "Apply custom color";
            Cancel.AccessibleName = "Cancel custom color";
            Cancel.TabIndex = 3; Apply.TabIndex = 4;
            Apply.AutoSize = Cancel.AutoSize = false;
            Controls.AddRange(new Control[] { label, Field, Hue, hexFrame, Cancel, Apply });
            Field.Edited += Pick;
            Hue.Edited += Pick;
            Hex.TextChanged += delegate {
                Draft = AccentColors.FromInput(Hex.Text);
                if (Draft != null) PreviewColor = Draft;
                Apply.Enabled = Draft != null;
                label.Text = Draft == null ? "Enter six hex digits" : "Custom color";
                int rgb;
                if (!fromPointer && AccentColors.TryRgb(Draft, out rgb))
                    SyncPicker(hsv.FromColor(Color.FromArgb(unchecked((int)0xff000000) | rgb)));
                hexFrame.Invalidate();
                if (PreviewChanged != null) PreviewChanged();
            };
            hexFrame.Paint += DrawChip;
        }
        internal void BeginEdit(string color)
        {
            Hex.Text = color;
            Hex.SelectAll(); Hex.Focus();
        }
        void SyncPicker(AccentHsv value)
        {
            hsv = value;
            Field.SetColor(hsv); Hue.SetColor(hsv);
        }
        void Pick(AccentHsv value)
        {
            SyncPicker(value);
            fromPointer = true;
            try { Hex.Text = AccentColors.Hex(hsv.Rgb.ToArgb()); }
            finally { fromPointer = false; }
        }
        void DrawChip(object sender, PaintEventArgs e)
        {
            int side = hexFrame.Height / 2, gap = side / 2;
            Rectangle square = new Rectangle(gap, gap, side, side);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = NativeChrome.Rounded(square, side / 5))
            using (var brush = new SolidBrush(Draft == null ? Ui.Surface : hsv.Rgb))
            using (var outline = new Pen(Ui.Muted)) {
                e.Graphics.FillPath(brush, path);
                e.Graphics.DrawPath(outline, path);
                if (Draft == null) e.Graphics.DrawLine(outline, square.Left, square.Bottom, square.Right, square.Top);
            }
        }
        void Commit()
        {
            if (Draft == null) { Hex.Focus(); return; }
            if (Applied != null) Applied(Draft);
        }
        void CloseEditor() { if (Canceled != null) Canceled(); }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { CloseEditor(); return true; }
            if (keyData == Keys.Enter && !Cancel.Focused && !Apply.Focused) { Commit(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
        internal void Arrange(int x, int y, int width, int dpi, int available = 0)
        {
            int gap = Math.Max(4, 8 * dpi / 96);
            int height = Math.Max(36 * dpi / 96, Math.Max(Font.Height + gap, Hex.PreferredHeight + gap));
            int action = Math.Max(74 * dpi / 96, TextRenderer.MeasureText(Cancel.Text, Cancel.Font).Width + gap * 3);
            int field = Math.Max(110 * dpi / 96, TextRenderer.MeasureText("#FFFFFF", Hex.Font).Width + height + gap);
            int heading = Math.Max(21 * dpi / 96, label.Font.Height + gap / 2);
            int strip = Math.Max(24 * dpi / 96, gap * 3);
            bool stacked = width < field + action * 2 + gap * 2;
            int second = stacked ? height + gap : 0;
            int fixedHeight = heading + gap * 3 + strip + height + second;
            int gradient = Math.Max(110 * dpi / 96, available - fixedHeight);
            SetBounds(x, y, width, gradient + fixedHeight);
            label.SetBounds(0, 0, width, heading);
            Field.SetScale(dpi); Hue.SetScale(dpi);
            Field.SetBounds(0, label.Bottom + gap, width, gradient);
            Hue.SetBounds(0, Field.Bottom + gap, width, strip);
            int row = Hue.Bottom + gap;
            int buttonWidth = stacked ? (width - gap) / 2 : action;
            int pad = Math.Max(1, Math.Min((height - Hex.Height) / 2, height - Hex.PreferredSize.Height - 3));
            hexFrame.Padding = new Padding(height - gap / 2, pad, gap, 1);
            hexFrame.SetBounds(0, row, stacked ? width : width - 2 * (buttonWidth + gap), height);
            Cancel.SetBounds(width - 2 * buttonWidth - gap, row + second, buttonWidth, height);
            Apply.SetBounds(width - buttonWidth, row + second, buttonWidth, height);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed) label.Font.Dispose();
            base.Dispose(disposing);
        }
    }
}
