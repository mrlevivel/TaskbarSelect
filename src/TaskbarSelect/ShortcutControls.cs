using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TaskbarSelect
{
    // Only the visual representation is abbreviated. Native button text, help,
    // the saved settings and the editor's key list keep the full key names.
    internal static class ShortcutKeys
    {
        internal const TextFormatFlags TextFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsClipping;
        internal static Color Warning {
            get { return SystemInformation.HighContrast ? Ui.Text : Ui.Dark ? Color.FromArgb(255, 195, 121) : Color.FromArgb(145, 73, 0); }
        }
        internal static string[] Parts(string text)
        {
            string[] parts = text.Split(new[] { " + " }, StringSplitOptions.None);
            int last = parts.Length - 1;
            switch (parts[last]) {
                case "Left Arrow": parts[last] = "\u2190"; break;
                case "Right Arrow": parts[last] = "\u2192"; break;
                case "Up Arrow": parts[last] = "\u2191"; break;
                case "Down Arrow": parts[last] = "\u2193"; break;
            }
            return parts;
        }
        static int WidthOf(string part, Font font, int unit)
        {
            return Math.Max(unit * 6, TextRenderer.MeasureText(part, font, Size.Empty, TextFlags).Width + unit * 2);
        }
        internal static int Width(string[] parts, Font font, int unit)
        {
            int width = 0;
            foreach (string part in parts) width += WidthOf(part, font, unit) + unit;
            return Math.Max(0, width - unit);
        }
        internal static void Draw(Graphics g, Rectangle bounds, string[] parts, Font font, int unit, bool centered, bool enabled, bool hot)
        {
            Color ink = enabled ? Ui.Text : Ui.Muted;
            bool contrast = SystemInformation.HighContrast;
            if (hot && contrast) ink = SystemColors.HighlightText;
            int x = bounds.Right - Width(parts, font, unit);
            if (centered) x = (bounds.Left + x) / 2;
            int height = Math.Max(unit * 6, font.Height + unit * 2);
            int y = bounds.Top + (bounds.Height - height) / 2;
            using (var edge = new Pen(contrast ? ink : hot ? Ui.Accent : ControlPaint.Light(Ui.Line, Ui.Dark ? .14f : 0f)))
            using (var fill = new SolidBrush(contrast ? (hot ? Ui.Hover : Ui.Card) : Ui.Dark ? Color.FromArgb(45, 50, 58) : Ui.Surface)) {
                foreach (string part in parts) {
                    int width = WidthOf(part, font, unit);
                    var cap = new Rectangle(x, y, width, height);
                    if (part != "Off") {
                        using (var path = NativeChrome.Rounded(new RectangleF(x, y, width - 1, height - 1), unit)) {
                            g.FillPath(fill, path);
                            g.DrawPath(edge, path);
                            g.DrawLine(edge, x + unit, cap.Bottom - 2, cap.Right - unit, cap.Bottom - 2);
                        }
                    }
                    TextRenderer.DrawText(g, part, font, cap, ink, TextFlags | TextFormatFlags.HorizontalCenter);
                    x += width + unit;
                }
            }
        }
    }

    // One keyboard stop and one hit target, from the action name through the
    // last key. Glyphs are standard Windows system font symbols.
    internal sealed class ShortcutButton : Button
    {
        readonly string glyph;
        readonly int number;
        string[] parts = new string[0];
        string caption;
        bool hot;
        internal bool Divider;
        bool stacked;
        int unit = 4;
        Font KeyFont() { return new Font(Font.FontFamily, Math.Max(8.5f, Font.SizeInPoints * .9f)); }
        int IconWidth(Font small)
        {
            return number == 0 ? 4 * unit : Math.Max(6 * unit,
                TextRenderer.MeasureText(glyph, small, Size.Empty, ShortcutKeys.TextFlags).Width + 2 * unit);
        }
        internal int MeasureRow(int width, int rowHeight, int u)
        {
            unit = u;
            int nameWidth = TextRenderer.MeasureText(Caption, Font, Size.Empty, ShortcutKeys.TextFlags).Width;
            using (var small = KeyFont())
                stacked = width < nameWidth + IconWidth(small) + ShortcutKeys.Width(parts, small, unit) + 8 * unit;
            return stacked ? rowHeight + 7 * u : rowHeight;
        }
        internal string Caption {
            get { return caption; }
            set { if (caption != value) { caption = value; Invalidate(); } }
        }
        internal ShortcutButton(string name, string glyph, int number)
        {
            caption = name; this.glyph = glyph; this.number = number;
            AutoSize = false; UseMnemonic = false; TabStop = true; Margin = Padding.Empty;
            MinimumSize = new Size(1, 34); FlatStyle = FlatStyle.Flat;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnTextChanged(EventArgs e)
        {
            parts = ShortcutKeys.Parts(Text);
            base.OnTextChanged(e);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); hot = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            bool hover = hot && Enabled;
            Color ink = hover && SystemInformation.HighContrast ? SystemColors.HighlightText : Enabled ? Ui.Text : Ui.Muted;
            Color secondary = hover && SystemInformation.HighContrast ? ink : Ui.Muted;
            int u = unit;
            if (Width < 3 || Height < 3) return;
            g.Clear(Ui.Card);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (hover) {
                using (var shape = NativeChrome.Rounded(new RectangleF(0, 0, Width - 1, Height - 1), u))
                using (var brush = new SolidBrush(Ui.Hover)) g.FillPath(brush, shape);
            } else if (Divider) {
                using (var pen = new Pen(Ui.Line)) g.DrawLine(pen, u * 2, 0, Width - u * 2, 0);
            }
            using (var small = KeyFont()) {
                int right = Width - 2 * u;
                int left = 2 * u;
                int split = right - ShortcutKeys.Width(parts, small, u);
                int iconWidth = IconWidth(small);
                // A very wide custom combination gets its own line. Never
                // truncate a key, even when the friendly display name is long.
                int titleHeight = stacked ? Height / 2 : Height;
                var icon = new Rectangle(left, (titleHeight - u * 5) / 2, iconWidth, 5 * u);
                if (number != 0) {
                    using (var path = NativeChrome.Rounded(icon, Math.Max(1, u - 1)))
                    using (var pen = new Pen(secondary)) g.DrawPath(pen, path);
                    TextRenderer.DrawText(g, glyph, small, icon, ink, ShortcutKeys.TextFlags | TextFormatFlags.HorizontalCenter);
                } else {
                    using (var symbols = new Font("Segoe MDL2 Assets", Font.SizeInPoints))
                        TextRenderer.DrawText(g, glyph, symbols, icon, secondary, ShortcutKeys.TextFlags | TextFormatFlags.HorizontalCenter);
                }
                left += iconWidth + u * 2;
                var name = new Rectangle(left, 0, Math.Max(0, (stacked ? right : split - u * 2) - left), titleHeight);
                TextRenderer.DrawText(g, Caption, Font, name, ink, ShortcutKeys.TextFlags | TextFormatFlags.EndEllipsis);
                var keyArea = new Rectangle(2 * u, stacked ? titleHeight : 0, Math.Max(1, right - 2 * u), stacked ? Height - titleHeight : Height);
                ShortcutKeys.Draw(g, keyArea, parts, small, u, false, Enabled, hover);
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -2, -2), ink, hover ? Ui.Hover : Ui.Card);
        }
    }

    internal sealed class ShortcutRow : Panel
    {
        internal readonly ShortcutButton Binding;
        internal readonly Label Status;
        internal readonly string Help;
        internal readonly Keys Suggested;
        internal readonly int Number;
        internal readonly string Title;
        internal bool HasDetail { get; private set; }
        internal Keys Choice { get; private set; }
        internal string Failure { get; private set; }
        string lastCaption;
        bool? lastEnabled;
        internal ShortcutRow(string title, string caption, string glyph, string help, Keys suggested, int number = 0)
        {
            Title = title; Help = help; Suggested = suggested; Number = number;
            Margin = Padding.Empty; TabStop = false; DoubleBuffered = true;
            Binding = new ShortcutButton(caption, glyph, number) {
                AccessibleName = title == "Undo shortcut" ? "Change Undo shortcut" :
                    number > 0 ? "Change move to Display " + number + " shortcut" : "Change " + title.ToLowerInvariant()
            };
            Status = Ui.Label("");
            Status.AccessibleName = title + " status";
            Status.AutoEllipsis = false; Status.Dock = DockStyle.None; Status.Margin = Padding.Empty; Status.Visible = false;
            Status.Cursor = Cursors.Hand;
            Status.Click += delegate { Binding.PerformClick(); };
            Controls.Add(Binding); Controls.Add(Status);
        }
        internal bool UpdateBinding(bool enabled, Keys choice, string state, bool paused)
        {
            string text = paused && state == "Shortcut active" ? state + " | Paused" : state;
            if (lastEnabled == enabled && Choice == choice && Status.Text == text && Binding.Caption == lastCaption) return false;
            lastEnabled = enabled;
            lastCaption = Binding.Caption;
            Choice = choice;
            Binding.Enabled = enabled;
            Binding.Text = GlobalShortcut.Format(choice);
            Failure = state == "Shortcut active" || state == "Shortcut off" ? null : state;
            HasDetail = Failure != null || text != state;
            Status.Text = text;
            Status.Visible = HasDetail;
            SetColors();
            return true;
        }
        internal void SetColors() { Status.ForeColor = Failure == null ? Ui.Muted : ShortcutKeys.Warning; }
        internal int Arrange(int left, int top, int width, int rowHeight, int inset, bool divider)
        {
            rowHeight = Binding.MeasureRow(width, rowHeight, inset);
            int detail = HasDetail ? TextRenderer.MeasureText(Status.Text, Status.Font, new Size(Math.Max(1, width - 4 * inset), Int32.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + inset * 2 : 0;
            if (divider != Binding.Divider) { Binding.Divider = divider; Binding.Invalidate(); }
            SetBounds(left, top, width, rowHeight + detail);
            Binding.SetBounds(0, 0, width, rowHeight);
            Status.SetBounds(inset * 2, rowHeight, Math.Max(1, width - 4 * inset), detail);
            return rowHeight + detail;
        }
    }

    // The page owns the vertical extent. The tab handles scrolling so focus
    // and keyboard navigation can always reveal the complete native control.
    internal sealed class ShortcutOverview : Panel
    {
        readonly SettingsCard master, move, focus, actions, options;
        readonly ToggleSwitch keyboard, fullscreen, snapping;
        readonly Label summary, snapState, empty;
        readonly Label masterTitle, moveTitle, focusTitle, actionTitle;
        readonly Label moveHelp, focusHelp, fullscreenHelp, snapHelp;
        readonly SectionRule actionDivider = new SectionRule(), optionDivider = new SectionRule();
        ShortcutRow[] monitors = new ShortcutRow[0], directions, windowActions;
        float scale = 1;
        bool arranging;
        internal IEnumerable<ShortcutRow> Rows { get { return monitors.Concat(directions).Concat(windowActions); } }

        internal ShortcutOverview(ToggleSwitch keyboard, Label summary, ToggleSwitch fullscreen, ToggleSwitch snapping,
            Label snapState, Func<string,string,Label> info)
        {
            this.keyboard = keyboard; this.summary = summary; this.fullscreen = fullscreen;
            this.snapping = snapping; this.snapState = snapState;
            DoubleBuffered = true; Dock = DockStyle.Top; TabStop = false;
            master = Card("Keyboard shortcuts"); move = Card("Move to display");
            focus = Card("Switch focus"); actions = Card("Window actions"); options = Card("Window movement options");
            masterTitle = Heading(master, ""); moveTitle = Heading(move, "\uE7F4");
            focusTitle = Heading(focus, "\uE81E"); actionTitle = Heading(actions, "\uE737");
            moveHelp = info(move.AccessibleName, "Move the active window, including this settings window, to a numbered display. The numbers match the Displays map.");
            focusHelp = info(focus.AccessibleName, "Focus the nearest window in that direction, even across displays. Pause moves also pauses focus and layout shortcuts.");
            fullscreenHelp = info("Fullscreen movement", fullscreen.AccessibleDescription);
            snapHelp = info("Experimental snapping", snapping.AccessibleDescription);
            empty = Ui.Label("No available display numbers.");
            foreach (Control c in new Control[] { summary, keyboard, snapping, fullscreen, snapState, empty, actionDivider, optionDivider })
                c.Dock = DockStyle.None;
            summary.AutoEllipsis = snapState.AutoEllipsis = false;
            master.Controls.AddRange(new Control[] { summary, keyboard });
            move.Controls.AddRange(new Control[] { moveHelp, empty });
            focus.Controls.Add(focusHelp);
            actions.Controls.Add(actionDivider);
            fullscreen.Controls.Add(fullscreenHelp);
            snapping.Controls.Add(snapHelp);
            options.Controls.AddRange(new Control[] { fullscreen, snapping, optionDivider, snapState });
            snapping.TabIndex = 1;
            actionDivider.TabStop = optionDivider.TabStop = false;
            keyboard.TabIndex = fullscreen.TabIndex = 0;
        }
        SettingsCard Card(string title)
        {
            var card = new SettingsCard { AccessibleName = title, Dock = DockStyle.None, Padding = Padding.Empty, TabIndex = Controls.Count };
            Controls.Add(card); return card;
        }
        static Label Heading(SettingsCard card, string glyph)
        {
            var label = new SettingsHeading(glyph) { Text = card.AccessibleName, AccessibleName = card.AccessibleName };
            card.Controls.Add(label); return label;
        }
        internal void AddRows(ShortcutRow[] focusRows, ShortcutRow[] actionsRows)
        {
            directions = focusRows;
            windowActions = actionsRows;
            for (int i = 0; i < focusRows.Length; i++) { focusRows[i].TabIndex = i; focus.Controls.Add(focusRows[i]); }
            for (int i = 0; i < actionsRows.Length; i++) { actionsRows[i].TabIndex = i; actions.Controls.Add(actionsRows[i]); }
        }
        internal void SetMonitors(ShortcutRow[] rows)
        {
            monitors = rows;
            move.SuspendLayout();
            try {
                for (int i = 0; i < rows.Length; i++) {
                    rows[i].TabIndex = 2 + i;
                    if (rows[i].Parent != move) move.Controls.Add(rows[i]);
                }
                Ui.Theme(move);
            } finally { move.ResumeLayout(); }
        }
        static int TextHeight(Label label, int width)
        {
            return TextRenderer.MeasureText(label.Text, label.Font, new Size(Math.Max(1, width), Int32.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
        }
        static void Title(Label label, Label help, int u, int height)
        {
            int w = TextRenderer.MeasureText(label.Text, label.Font).Width + 7 * u;
            label.SetBounds(4 * u, 1, w, height - 1);
            if (help != null) help.SetBounds(label.Right, (height - 6 * u) / 2, 6 * u, 6 * u);
        }
        static int Column(ShortcutRow[] rows, int start, int count, int left, int top, int width, int height, int u)
        {
            for (int i = 0; i < count; i++) top += rows[start + i].Arrange(left, top, width, height, u, i != 0);
            return top;
        }
        static void Option(ToggleSwitch toggle, Label help, int left, int width, int height, int u)
        {
            toggle.SetBounds(left, 2 * u, width, height);
            int textWidth = TextRenderer.MeasureText(toggle.Text, toggle.Font).Width;
            help.SetBounds(Math.Min(textWidth + u, width - 18 * u), (height - 6 * u) / 2, 6 * u, 6 * u);
        }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            scale *= factor.Width;
            base.ScaleControl(factor, specified);
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (arranging || windowActions == null || ClientSize.Width < 1 || Disposing || IsDisposed) return;
            arranging = true;
            try {
                // The tab can gain a scrollbar when a conflict appears. Use
                // the resulting client width for the cards on that same pass.
                int previousWidth = ClientSize.Width;
                ArrangeCards();
                if (ClientSize.Width != previousWidth) ArrangeCards();
            } finally { arranging = false; }
        }
        void ArrangeCards()
        {
            int u = Math.Max(2, (int)Math.Round(scale * 4));
            int margin = 3 * u, w = Math.Max(1, ClientSize.Width - margin * 2);
            int col = Math.Max(1, (w - margin) / 2), row = Math.Max(Font.Height + 5 * u, 11 * u);
            bool split = col >= 74 * u;
            int width = split ? col : w;
            int inset = 2 * u, inner = Math.Max(1, width - 2 * inset);
            int y = margin, h = Math.Max(Font.Height + 4 * u, 10 * u);
            int textWidth = Math.Max(1, w - 31 * u);
            int mainHeight = masterTitle.Font.Height + TextHeight(summary, textWidth) + 6 * u;
            master.SetBounds(margin, y, w, mainHeight);
            masterTitle.SetBounds(5 * u, 2 * u, textWidth, masterTitle.Font.Height + u);
            summary.SetBounds(4 * u, masterTitle.Bottom, textWidth, mainHeight - masterTitle.Bottom - 2 * u);
            keyboard.SetBounds(w - 22 * u, (mainHeight - row) / 2, 18 * u, row);
            y = master.Bottom + margin;
            Title(moveTitle, moveHelp, u, h);
            Title(focusTitle, focusHelp, u, h);
            int first = Column(monitors, 0, monitors.Length, inset, h, inner, row, u);
            empty.Visible = monitors.Length == 0;
            if (monitors.Length == 0) { empty.SetBounds(4 * u, h, Math.Max(1, inner - 4 * u), row); first += row; }
            int second = Column(directions, 0, directions.Length, inset, h, inner, row, u);
            if (split) first = second = Math.Max(first, second);
            move.SetBounds(margin, y, width, first + inset);
            focus.SetBounds(split ? margin * 2 + col : margin, split ? y : move.Bottom + margin,
                split ? w - margin - col : w, second + inset);
            y = focus.Bottom + margin;
            Title(actionTitle, null, u, h);
            int count = split ? windowActions.Length / 2 : windowActions.Length;
            int bottom = Column(windowActions, 0, count, inset, h, inner, row, u);
            if (split) bottom = Math.Max(bottom, Column(windowActions, count, windowActions.Length - count,
                col + margin + inset, h, inner, row, u));
            actions.SetBounds(margin, y, w, bottom + inset);
            actionDivider.Visible = optionDivider.Visible = split;
            actionDivider.SetBounds(w / 2, h, 1, bottom - h);
            int optionWidth = Math.Max(1, width - 8 * u);
            Option(fullscreen, fullscreenHelp, 4 * u, optionWidth, h, u);
            Option(snapping, snapHelp, split ? col + margin + 4 * u : 4 * u, optionWidth, h, u);
            optionDivider.SetBounds(w / 2, 4 * u, 1, h - 4 * u);
            if (!split) snapping.Top += h;
            bottom = (split ? h : 2 * h) + 4 * u;
            bool show = !String.IsNullOrEmpty(snapState.Text) && !snapState.Text.StartsWith("Off ", StringComparison.Ordinal);
            snapState.Visible = show;
            if (show) {
                snapState.SetBounds(4 * u, bottom - u, Math.Max(1, w - 8 * u), TextHeight(snapState, w - 8 * u));
                bottom = snapState.Bottom + 3 * u;
            }
            options.SetBounds(margin, actions.Bottom + margin, w, bottom);
            Height = options.Bottom + margin;
        }
    }

}
