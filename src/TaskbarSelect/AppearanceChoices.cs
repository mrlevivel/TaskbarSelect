using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal enum AppearanceChoiceKind { Finish, Lighting, Accent }

    // The checked native radio button is the selection. There is no hidden
    // combo box, separate input proxy, or settings persistence in this page.
    internal sealed class AppearanceChoiceGrid : Panel
    {
        readonly string[] items;
        readonly AppearanceChoiceCard[] cards;
        readonly int[] displayOrder;
        readonly AppearanceChoiceKind kind;
        internal readonly CustomAccentButton CustomButton;
        readonly ToolTip tips = new ToolTip { ShowAlways = true, InitialDelay = 450 };
        int dpi = 96;
        bool changing, ready;
        internal event EventHandler SelectedIndexChanged;
        internal string[] Items { get { return (string[])items.Clone(); } }
        internal AppearanceChoiceCard[] Cards { get { return (AppearanceChoiceCard[])cards.Clone(); } }
        internal AppearanceChoiceCard[] DisplayOrder
        { get { return Array.ConvertAll(displayOrder, index => cards[index]); } }
        internal int SelectedIndex
        {
            get { return Array.FindIndex(cards, card => card.Checked); }
            set {
                if (value < -1 || value >= cards.Length) throw new ArgumentOutOfRangeException("value");
                if (value == SelectedIndex) return;
                changing = true;
                try {
                    for (int i = 0; i < cards.Length; i++) {
                        cards[i].Checked = i == value;
                        cards[i].TabStop = i == value || (value == -1 && cards[i].TabIndex == 0);
                    }
                } finally { changing = false; }
                RaiseSelection();
            }
        }
        internal string SelectedItem { get { int index = SelectedIndex; return index < 0 ? null : items[index]; } }

        internal AppearanceChoiceGrid(string[] labels, string[] descriptions, AppearanceChoiceKind kind)
        {
            if (labels == null || descriptions == null || labels.Length != descriptions.Length || labels.Length == 0)
                throw new ArgumentException("Appearance choices need matching labels and descriptions.");
            this.kind = kind;
            items = (string[])labels.Clone();
            cards = new AppearanceChoiceCard[items.Length];
            Margin = Padding.Empty; TabStop = false; AccessibleRole = AccessibleRole.Grouping;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            // Canonical settings IDs never depend on color family or screen order.
            var order = new List<int>();
            if (kind == AppearanceChoiceKind.Accent)
                foreach (string family in FocusAppearance.AccentFamilyLabels)
                    foreach (string name in FocusAppearance.AccentFamilyPresets(family)) {
                        int index = Array.IndexOf(items, name);
                        if (index >= 0) order.Add(index);
                    }
            for (int i = 0; i < items.Length; i++) if (!order.Contains(i)) order.Add(i);
            displayOrder = order.ToArray();
            for (int i = 0; i < displayOrder.Length; i++) {
                int index = displayOrder[i];
                var card = new AppearanceChoiceCard(items[index], descriptions[index], kind, index) { TabIndex = i, TabStop = i == 0 };
                card.CheckedChanged += delegate(object sender, EventArgs args) {
                    if (!changing && ((RadioButton)sender).Checked) RaiseSelection();
                };
                cards[index] = card; Controls.Add(card);
                tips.SetToolTip(card, kind == AppearanceChoiceKind.Accent ? card.Text : card.Description);
            }
            if (kind == AppearanceChoiceKind.Accent) {
                CustomButton = new CustomAccentButton { TabIndex = cards.Length };
                Controls.Add(CustomButton);
                tips.SetToolTip(CustomButton, "Custom color. Pick a color or type a six-digit hex value.");
            }
            ready = true; PerformLayout();
        }
        void RaiseSelection()
        {
            EventHandler handler = SelectedIndexChanged; if (handler != null) handler(this, EventArgs.Empty);
        }
        int D(int pixels) { return Ui.Pixels(pixels, dpi); }
        public override Size GetPreferredSize(Size proposedSize)
        {
            int width = proposedSize.Width > 0 ? proposedSize.Width : Math.Max(1, Width);
            return new Size(width, ready ? Arrange(width, false) : 1);
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (ready && ClientSize.Width > 0) Arrange(ClientSize.Width, true);
        }
        int Arrange(int width, bool apply)
        {
            int y = 0, next = 0;
            bool swatches = kind == AppearanceChoiceKind.Accent;
            int total = cards.Length + (CustomButton == null ? 0 : 1);
            int gap = swatches ? D(2) : D(7);
            int columns = 1;
            if (swatches) {
                int maximum = Math.Max(1, Math.Min(total, (width + gap) / D(41)));
                int rows = (total + maximum - 1) / maximum;
                columns = (total + rows - 1) / rows;
            } else if (kind == AppearanceChoiceKind.Lighting && width >= D(248)) columns = 2;
            while (next < total) {
                int row = columns;
                int cell = Math.Max(1, (width - gap * (row - 1)) / row);
                int count = Math.Min(row, total - next);
                int height = D(40);
                if (!swatches)
                    for (int i = 0; i < count; i++)
                        height = Math.Max(height, cards[displayOrder[next + i]].GetPreferredSize(new Size(cell, 0)).Height);
                for (int i = 0; apply && i < count; i++) {
                    int x = i * (cell + gap);
                    Control control = next + i == cards.Length ? (Control)CustomButton : cards[displayOrder[next + i]];
                    control.SetBounds(x, y, i == row - 1 ? width - x : cell, height);
                }
                next += count;
                y += height + (next < total ? gap : 0);
            }
            return y;
        }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            dpi = Math.Max(1, (int)Math.Round(dpi * factor.Width));
            base.ScaleControl(factor, specified);
        }
        protected override void Dispose(bool disposing)
        { if (disposing) tips.Dispose(); base.Dispose(disposing); }
    }

    internal sealed class AppearanceChoiceCard : RadioButton
    {
        internal readonly AppearanceChoiceKind Kind;
        internal readonly string Description, PresetName;
        internal readonly int ChoiceIndex;
        internal Rectangle PreviewBounds { get; private set; }
        internal Rectangle TitleBounds { get; private set; }
        internal Rectangle RadioBounds { get; private set; }
        internal Rectangle WidthBounds { get; private set; }
        int dpi = 96;
        bool hover;
        string accent = "Original";
        const TextFormatFlags LabelFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;
        const TextFormatFlags StrokeFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right;
        internal AppearanceChoiceCard(string title, string details, AppearanceChoiceKind kind, int choiceIndex)
        {
            Kind = kind; ChoiceIndex = choiceIndex; Description = details;
            PresetName = kind == AppearanceChoiceKind.Accent ? FocusAppearance.AccentStorageName(title) : null;
            Text = PresetName == null ? title : FocusAppearance.AccentLabel(PresetName);
            AutoCheck = true; AutoSize = false; UseMnemonic = false;
            AccessibleName = Text; AccessibleDescription = details; AccessibleRole = AccessibleRole.RadioButton;
            if (PresetName != null) AccessibleDescription += " Color family: " + FocusAppearance.AccentFamily(PresetName) + ".";
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        int D(int pixels) { return Ui.Pixels(pixels, dpi); }
        internal void SetAccent(string value) { if (accent != value) { accent = value; Invalidate(); } }
        string Stroke { get { return ChoiceIndex == 0 ? "2 px" : "1 px"; } }
        int Measure(int width, bool place)
        {
            int height = D(40), inset = D(10), gap = D(8), indicator = D(13);
            if (Kind == AppearanceChoiceKind.Accent) {
                int side = Math.Max(1, Math.Min(D(28), Math.Min(width, Height) - D(10)));
                if (place) PreviewBounds = new Rectangle((width - side) / 2, (Height - side) / 2, side, side);
                return height;
            }
            bool finish = Kind == AppearanceChoiceKind.Finish;
            int icon = finish ? D(27) : indicator;
            int left = inset + icon + gap;
            int end = width - inset - (finish ? indicator + gap : 0);
            int natural = TextRenderer.MeasureText(Text, Font, Size.Empty, LabelFlags).Width;
            int tail = finish ? TextRenderer.MeasureText(Stroke, Font, Size.Empty, StrokeFlags).Width + D(3) : 0;
            bool showWidth = finish && end - left >= natural + tail + gap * 2;
            int titleWidth = Math.Max(1, end - left - (showWidth ? tail + gap : 0));
            int textHeight = TextRenderer.MeasureText(Text, Font, new Size(titleWidth, Int32.MaxValue), LabelFlags).Height;
            if (place) {
                RadioBounds = new Rectangle(finish ? width - inset - indicator : inset, (Height - indicator) / 2, indicator, indicator);
                PreviewBounds = finish ? new Rectangle(inset, (Height - D(18)) / 2, icon, D(18)) : Rectangle.Empty;
                TitleBounds = new Rectangle(left, (Height - textHeight) / 2, titleWidth, textHeight);
                WidthBounds = showWidth ? new Rectangle(end - tail, (Height - textHeight) / 2, tail, textHeight) : Rectangle.Empty;
            }
            return Math.Max(height, textHeight + D(14));
        }
        public override Size GetPreferredSize(Size size)
        { int width = size.Width > 0 ? size.Width : D(120); return new Size(width, Measure(width, false)); }
        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); Measure(Width, true); }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        { dpi = Math.Max(1, (int)Math.Round(dpi * factor.Width)); base.ScaleControl(factor, specified); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); PerformLayout(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent == null ? Ui.Card : Parent.BackColor);
            if (Width < D(15) || Height < D(15)) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool contrast = SystemInformation.HighContrast;
            bool hot = Enabled && hover;
            Color ink = Enabled ? (contrast && hot ? SystemColors.HighlightText : Ui.Text) : (contrast ? SystemColors.GrayText : Ui.Muted);
            Color selected = contrast ? ink : Ui.Accent;
            if (Kind == AppearanceChoiceKind.Accent) DrawSwatch(g, contrast);
            else {
                Color face = hot ? Ui.Hover : Ui.Surface;
                if (!contrast && Checked && Enabled) face = Blend(face, selected);
                using (var path = NativeChrome.Rounded(new RectangleF(.75f, .75f, Width - 1.5f, Height - 1.5f), contrast ? 0 : D(5)))
                using (var fill = new SolidBrush(face))
                using (var outline = new Pen(Checked ? selected : Ui.Line, Checked ? D(1) : 1)) {
                    g.FillPath(fill, path); g.DrawPath(outline, path);
                }
                if (Kind == AppearanceChoiceKind.Finish) {
                    // Both stroke samples stay unlit, even during a live reveal.
                    Color color = contrast ? ink : ChoiceIndex == 0 ? FocusAppearance.Inset(accent, Ui.Dark) : FocusAppearance.Accent(accent, Ui.Dark);
                    g.SmoothingMode = SmoothingMode.None;
                    using (var surface = new SolidBrush(Ui.Surface)) g.FillRectangle(surface, PreviewBounds);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    float stroke = D(ChoiceIndex == 0 ? 2 : 1);
                    var box = new RectangleF(PreviewBounds.X + stroke / 2, PreviewBounds.Y + stroke / 2,
                        PreviewBounds.Width - stroke, PreviewBounds.Height - stroke);
                    using (var path = NativeChrome.Rounded(box, D(3)))
                    using (var pen = new Pen(color, stroke)) g.DrawPath(pen, path);
                    if (!WidthBounds.IsEmpty) TextRenderer.DrawText(g, Stroke, Font, WidthBounds, contrast ? ink : Ui.Muted, StrokeFlags);
                }
                TextRenderer.DrawText(g, Text, Font, TitleBounds, ink, LabelFlags);
                Rectangle dot = RadioBounds;
                using (var pen = new Pen(Checked ? selected : ink, D(1))) g.DrawEllipse(pen, dot);
                if (Checked) using (var fill = new SolidBrush(selected)) g.FillEllipse(fill, Rectangle.Inflate(dot, -D(3), -D(3)));
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-2,-2), ink, BackColor);
        }
        void DrawSwatch(Graphics g, bool contrast)
        {
            Color swatch = FocusAppearance.Accent(PresetName, Ui.Dark);
            Rectangle r = PreviewBounds;
            using (var path = NativeChrome.Rounded(r, D(5)))
            using (var fill = new SolidBrush(swatch)) g.FillPath(fill, path);
            if (Checked || hover || contrast) {
                using (var path = NativeChrome.Rounded(Rectangle.Inflate(r, D(3), D(3)), D(7)))
                using (var outline = new Pen(Checked ? Ui.Text : Ui.Muted, Checked ? D(2) : D(1))) g.DrawPath(outline, path);
            }
            if (Checked) {
                Color ink = swatch.R * 299 + swatch.G * 587 + swatch.B * 114 > 155000 ? Color.Black : Color.White;
                using (var pen = new Pen(ink, D(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                    g.DrawLines(pen, new[] { new PointF(r.Left + r.Width * .26f, r.Top + r.Height * .51f),
                        new PointF(r.Left + r.Width * .44f, r.Top + r.Height * .69f), new PointF(r.Left + r.Width * .75f, r.Top + r.Height * .33f) });
                }
            }
        }
        static Color Blend(Color face, Color accent)
        { return Color.FromArgb((face.R * 9 + accent.R) / 10, (face.G * 9 + accent.G) / 10, (face.B * 9 + accent.B) / 10); }
    }
}
