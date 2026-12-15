using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed class ShortcutDialog : Form
    {
        readonly ToggleSwitch enabled = new ToggleSwitch("Enabled") { SwitchOnRight = true };
        readonly Modifier control = new Modifier("Ctrl"), alt = new Modifier("Alt"), shift = new Modifier("Shift");
        readonly MainKeyButton capture = new MainKeyButton();
        readonly ThemedComboBox key = new ThemedComboBox(true) {
            Dock = DockStyle.Fill, Margin = new Padding(0, 3, 3, 3), AccessibleName = "Choose main key from a list"
        };
        readonly Label titleLabel = Ui.Label(""), help = Ui.Label(""), error = Ui.Label("");
        readonly Label keyHint = Ui.Label(""), preview = Ui.Label(""), keyboardIcon = Ui.Label("\uE765");
        readonly TableLayoutPanel root;
        readonly SetupAction save;
        readonly Font bodyFont = new Font("Segoe UI", 10);
        readonly Font titleFont = new Font("Segoe UI", 12, FontStyle.Bold);
        readonly Font headingFont = new Font("Segoe UI Semibold", 10);
        readonly Font smallFont = new Font("Segoe UI", 9);
        readonly Font iconFont = new Font("Segoe MDL2 Assets", 11);
        readonly Keys[] choices = GlobalShortcut.AvailableKeys();
        readonly Keys initial;
        Func<Keys, string> assignedTo;
        string retry;
        bool updating;

        internal ShortcutDialog(Keys current, Action<Keys> apply)
            : this("Undo shortcut", current, apply) { }
        internal ShortcutDialog(string title, Keys current, Action<Keys> apply, Keys defaultChoice = Keys.None)
        {
            if (String.IsNullOrWhiteSpace(title)) throw new ArgumentException("A shortcut action title is required.", "title");
            Text = title; AccessibleName = title; Font = bodyFont; AutoScaleMode = AutoScaleMode.Dpi;
            enabled.AccessibleName = "Enable " + title;
            initial = current;
            ClientSize = new Size(466, 278); FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
            root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(18, 13, 18, 15) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 36, 0, 48, 105, 1 }) root.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
            titleLabel.Font = titleFont;
            titleLabel.Text = title;
            top.Controls.Add(titleLabel, 0, 0); top.Controls.Add(enabled, 1, 0);
            root.Controls.Add(top, 0, 0);
            help.AutoEllipsis = false;
            help.Text = "Choose two or more modifiers and a key.";
            root.Controls.Add(help, 0, 2);
            root.Controls.Add(BuildFields(), 0, 3);
            root.Controls.Add(new SectionRule { Margin = new Padding(3, 0, 3, 0) }, 0, 4);

            save = new SetupAction("Save", delegate {
                if (capture.Listening || !ValidateChoice()) return;
                try { apply(SelectedShortcut); DialogResult = DialogResult.OK; Close(); }
                catch (Exception exception) { ShowError(exception.Message); }
            });
            var cancel = Ui.Button("Cancel", null, delegate { DialogResult = DialogResult.Cancel; Close(); });
            root.Controls.Add(BuildFooter(cancel), 0, 5);
            AcceptButton = save; CancelButton = cancel; Controls.Add(root); Ui.Theme(this);
            help.ForeColor = keyboardIcon.ForeColor = Ui.Muted;
            foreach (Control item in capture.Parent.Controls)
                if (item is Label && item.Font != headingFont) item.ForeColor = Ui.Muted;
            error.ForeColor = SystemInformation.HighContrast ? Ui.Text : Ui.Dark ? Color.FromArgb(255, 168, 162) : Color.FromArgb(169, 44, 44);

            foreach (Keys choice in choices) key.Items.Add(GlobalShortcut.KeyName(choice));
            enabled.Checked = current != Keys.None;
            Keys fallback = GlobalShortcut.IsValid(defaultChoice) && defaultChoice != Keys.None ? defaultChoice : GlobalShortcut.Default;
            SetChoice(GlobalShortcut.IsValid(current) && current != Keys.None ? current : fallback);
            enabled.CheckedChanged += delegate { UpdateChoice(); };
            control.CheckedChanged += delegate { UpdateChoice(); }; alt.CheckedChanged += delegate { UpdateChoice(); };
            shift.CheckedChanged += delegate { UpdateChoice(); }; key.SelectedIndexChanged += delegate { UpdateChoice(); };
            capture.Click += delegate { Listen(!capture.Listening); };
            capture.LostFocus += delegate { EndCapture(); };
            Deactivate += delegate { EndCapture(); };
            capture.KeyUp += delegate(object sender, KeyEventArgs e) {
                if (capture.Listening && IsModifier(e.KeyCode)) ShowHeldModifiers(e.Modifiers);
            };
        }

        Control BuildFields()
        {
            var fields = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 6, RowCount = 3 };
            foreach (int width in new[] { 33, 33, 34 }) fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
            foreach (int width in new[] { 30, 122, 42 }) fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
            foreach (int height in new[] { 26, 48, 25 }) fields.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            var modifierLabel = Ui.Label("Modifiers"); var keyLabel = Ui.Label("Main key");
            modifierLabel.Font = keyLabel.Font = headingFont;
            fields.Controls.Add(modifierLabel, 0, 0); fields.SetColumnSpan(modifierLabel, 3);
            fields.Controls.Add(keyLabel, 4, 0); fields.SetColumnSpan(keyLabel, 2);
            var plus = Ui.Label("+"); plus.TextAlign = ContentAlignment.MiddleCenter;
            capture.PencilFont = iconFont;
            control.Font = shift.Font = alt.Font = capture.Font = headingFont;
            fields.Controls.Add(control, 0, 1); fields.Controls.Add(alt, 1, 1); fields.Controls.Add(shift, 2, 1);
            fields.Controls.Add(plus, 3, 1);
            fields.Controls.Add(capture, 4, 1);
            fields.Controls.Add(key, 5, 1);
            var modifierHint = Ui.Label("Select at least two");
            modifierHint.Font = keyHint.Font = smallFont;
            fields.Controls.Add(modifierHint, 0, 2); fields.SetColumnSpan(modifierHint, 3);
            fields.Controls.Add(keyHint, 4, 2); fields.SetColumnSpan(keyHint, 2);
            return fields;
        }

        Control BuildFooter(Button cancel)
        {
            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0), ColumnCount = 3, RowCount = 1 };
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            var feedback = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            keyboardIcon.Dock = DockStyle.Left; keyboardIcon.Width = 26; keyboardIcon.Font = iconFont;
            keyboardIcon.TextAlign = ContentAlignment.MiddleCenter; keyboardIcon.AccessibleRole = AccessibleRole.None;
            preview.AccessibleRole = AccessibleRole.StaticText;
            preview.AutoEllipsis = error.AutoEllipsis = false;
            preview.Font = error.Font = smallFont;
            error.AccessibleName = "Shortcut availability";
            feedback.Controls.AddRange(new Control[] { error, preview, keyboardIcon });
            footer.Controls.Add(feedback, 0, 0);
            cancel.AutoSize = false; cancel.Dock = save.Dock = DockStyle.None;
            cancel.Anchor = save.Anchor = AnchorStyles.None;
            cancel.Size = save.Size = new Size(82, 34);
            cancel.Margin = save.Margin = Padding.Empty;
            footer.Controls.Add(cancel, 1, 0); footer.Controls.Add(save, 2, 0);
            return footer;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            SizePicker();
            capture.Focus();
            ShowError(error.Text);
        }
        void SizePicker()
        {
            key.DropDownWidth = capture.Width + key.Width;
            int chrome = key.Height - key.ItemHeight;
            if (capture.Height > chrome) key.ItemHeight = Math.Max(key.Font.Height + 2, capture.Height - chrome);
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) {
                titleFont.Dispose(); bodyFont.Dispose(); headingFont.Dispose(); smallFont.Dispose(); iconFont.Dispose();
            }
        }
        internal void DescribeAction(string action, string description, string failure, Func<Keys, string> assigned,
            List<Display> displays, Display target)
        {
            titleLabel.Text = action; help.Text = description;
            assignedTo = assigned; retry = failure;
            if (target != null) {
                var map = new DestinationMap(displays, target);
                int height = (int)Math.Round(116 * DeviceDpi / 96f);
                root.RowStyles[1].Height = height;
                ClientSize = new Size(ClientSize.Width, ClientSize.Height + height);
                root.Controls.Add(map, 0, 1);
            }
            UpdateChoice();
        }
        Keys SelectedShortcut
        {
            get {
                if (!enabled.Checked) return Keys.None;
                return (key.SelectedIndex < 0 ? Keys.None : choices[key.SelectedIndex]) |
                    (control.Checked ? Keys.Control : Keys.None) | (alt.Checked ? Keys.Alt : Keys.None) | (shift.Checked ? Keys.Shift : Keys.None);
            }
        }
        void ShowError(string message)
        {
            error.Text = message ?? "";
            bool warning = error.Text.Length != 0;
            error.Visible = warning;
            preview.Visible = keyboardIcon.Visible = !warning;
            if (!warning || !IsHandleCreated || error.Width <= 0 || error.Height <= 0) return;
            int wanted = TextRenderer.MeasureText(error.Text, error.Font, new Size(error.Width, Int32.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            if (wanted > error.Height)
                ClientSize = new Size(ClientSize.Width, ClientSize.Height + wanted - error.Height + 6);
        }
        bool ValidateChoice()
        {
            Keys choice = SelectedShortcut;
            bool retrying = choice == initial && !String.IsNullOrEmpty(retry);
            save.Text = retrying ? "Retry" : "Save";
            if (!GlobalShortcut.IsValid(choice)) { ShowError("Choose at least two modifiers."); return false; }
            string taken = choice == initial || choice == Keys.None || assignedTo == null ? null : assignedTo(choice);
            if (taken != null) { ShowError(taken + " already uses these keys."); return false; }
            ShowError(retrying ? retry : "");
            return choice != initial || retrying;
        }
        void SetChoice(Keys value)
        {
            updating = true;
            try {
                control.Checked = (value & Keys.Control) != 0;
                alt.Checked = (value & Keys.Alt) != 0;
                shift.Checked = (value & Keys.Shift) != 0;
                key.SelectedIndex = Array.IndexOf(choices, value & Keys.KeyCode);
            }
            finally { updating = false; }
            UpdateChoice();
        }
        void UpdateChoice()
        {
            if (updating) return;
            capture.Listening = false;
            control.Held = alt.Held = shift.Held = null;
            enabled.Text = enabled.Checked ? "On" : "Off";
            control.Enabled = alt.Enabled = shift.Enabled = key.Enabled = capture.Enabled = enabled.Checked;
            capture.Text = key.Text;
            capture.AccessibleName = "Change main key, currently " + key.Text;
            keyHint.Text = enabled.Checked ? "Click, then press a key" : "Shortcut off";
            preview.Text = GlobalShortcut.Format(SelectedShortcut);
            save.Primary = save.Enabled = ValidateChoice();
            capture.Invalidate(); save.Invalidate();
        }

        void Listen(bool start)
        {
            if (!start) { EndCapture(); return; }
            if (!enabled.Checked || !capture.Focus()) return;
            capture.Listening = true;
            capture.Text = "Press a key\u2026";
            capture.AccessibleName = "Press a key or full shortcut. Escape cancels.";
            keyHint.Text = "Esc to cancel";
            ShowError(null);
            ShowHeldModifiers(Keys.None);
            save.Primary = save.Enabled = false;
            save.Invalidate(); capture.Invalidate();
        }
        void EndCapture()
        {
            if (capture.Listening && !Disposing && !IsDisposed) UpdateChoice();
        }
        void ShowHeldModifiers(Keys modifiers)
        {
            Keys held = modifiers != Keys.None ? modifiers : SelectedShortcut & Keys.Modifiers;
            control.Held = (held & Keys.Control) != 0;
            alt.Held = (held & Keys.Alt) != 0;
            shift.Held = (held & Keys.Shift) != 0;
            preview.Text = GlobalShortcut.FormatModifiers(held) + "\u2026";
        }
        static bool IsModifier(Keys code)
        {
            return code == Keys.ControlKey || code == Keys.LControlKey || code == Keys.RControlKey ||
                code == Keys.ShiftKey || code == Keys.LShiftKey || code == Keys.RShiftKey ||
                code == Keys.Menu || code == Keys.LMenu || code == Keys.RMenu;
        }
        // A single key keeps the toggles. A complete chord replaces all of them at once.
        void AcceptKeys(Keys input)
        {
            Keys next;
            string problem = ReadKey(SelectedShortcut, input, out next);
            if (problem == null) SetChoice(next);
            else ShowError(problem);
        }
        internal static string ReadKey(Keys current, Keys input, out Keys next)
        {
            next = current;
            if (Array.IndexOf(GlobalShortcut.AvailableKeys(), input & Keys.KeyCode) < 0)
                return "Try a letter, number, arrow or a key from the list.";
            if ((input & Keys.Modifiers) != Keys.None && !GlobalShortcut.IsValid(input))
                return "Press the key alone or hold at least two modifiers.";
            next = (input & Keys.Modifiers) == Keys.None ? (current & Keys.Modifiers) | input : input;
            return null;
        }
        // Windows delivers shortcuts we already own through WM_HOTKEY. Consume them
        // while this editor has focus, including any late delivery after a keydown.
        internal bool HandleRegisteredShortcut(Keys shortcut)
        {
            if (IsDisposed || !Visible || (!ContainsFocus && ActiveForm != this)) return false;
            if (capture.Listening && capture.Focused) AcceptKeys(shortcut);
            return true;
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (capture.Focused) {
                // A held Space or Enter must not start another recording after capture.
                if ((msg.LParam.ToInt64() & (1L << 30)) != 0) return true;
                if (capture.Listening) {
                    Keys code = keyData & Keys.KeyCode;
                    if (code == Keys.Tab) { EndCapture(); return base.ProcessCmdKey(ref msg, keyData); }
                    if (code == Keys.Escape) EndCapture();
                    else if (IsModifier(code)) ShowHeldModifiers(keyData & Keys.Modifiers);
                    else AcceptKeys(keyData);
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        static Color SelectedFill
        {
            get {
                if (SystemInformation.HighContrast) return SystemColors.Highlight;
                Color accent = Ui.Accent, bg = Ui.Surface;
                return Color.FromArgb((bg.R * 7 + accent.R) / 8, (bg.G * 7 + accent.G) / 8, (bg.B * 7 + accent.B) / 8);
            }
        }
        static Color SelectedInk
        {
            get { return SystemInformation.HighContrast ? SystemColors.HighlightText : Ui.Dark ? Ui.Accent : Ui.Text; }
        }
        sealed class Modifier : CheckBox
        {
            bool? held;
            internal bool? Held { set { if (held != value) { held = value; Invalidate(); } } }
            internal Modifier(string name)
            {
                Text = AccessibleName = name; Dock = DockStyle.Fill; Cursor = Cursors.Hand;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width < 4 || Height < 4) return;
                var g = e.Graphics;
                g.Clear(Ui.Background);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                bool selected = Enabled && (held ?? Checked);
                Color ink = !Enabled ? Ui.Muted : selected ? SelectedInk : Ui.Text;
                Color fill = selected ? SelectedFill : Ui.Surface;
                float scale = DeviceDpi / 96f;
                using (var shape = NativeChrome.Rounded(new RectangleF(.6f, .6f, Width - 1.2f, Height - 1.2f), 5 * scale))
                using (var brush = new SolidBrush(fill))
                using (var pen = new Pen(selected ? Ui.Accent : Ui.Line)) { g.FillPath(brush, shape); g.DrawPath(pen, shape); }
                var text = ClientRectangle;
                if (selected) {
                    int check = (int)Math.Round(18 * scale);
                    text.X += check; text.Width -= check;
                    float x = Math.Max(5 * scale, (Width - check - TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width) / 2f);
                    float y = Height / 2f;
                    using (var pen = new Pen(ink, 1.8f * scale)) g.DrawLines(pen, new[] {
                        new PointF(x, y), new PointF(x + 4 * scale, y + 4 * scale), new PointF(x + 11 * scale, y - 4 * scale) });
                }
                TextRenderer.DrawText(g, Text, Font, text, ink, ShortcutKeys.TextFlags | TextFormatFlags.HorizontalCenter);
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4), ink, fill);
            }
        }
        sealed class MainKeyButton : Button
        {
            internal bool Listening;
            internal Font PencilFont;
            internal MainKeyButton()
            {
                Dock = DockStyle.Fill; Margin = new Padding(3, 3, 0, 3); Cursor = Cursors.Hand;
                AccessibleDescription = "Press a key to keep the selected modifiers, or enter a full shortcut.";
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width < 4 || Height < 4) return;
                var g = e.Graphics;
                Color fill = Listening ? SelectedFill : Ui.Surface;
                Color ink = !Enabled ? Ui.Muted : Listening ? SelectedInk : Ui.Text;
                g.Clear(fill);
                int edge = Math.Max(1, (int)Math.Ceiling(DeviceDpi / 96f));
                using (var pen = new Pen(Listening || (Focused && ShowFocusCues) ? Ui.Accent : Ui.Line)) {
                    for (int i = 0; i < edge; i++) g.DrawRectangle(pen, i, i, Width - 1 - i * 2, Height - 1 - i * 2);
                    if (Listening) g.DrawLine(pen, 0, Height - 1 - edge, Width, Height - 1 - edge);
                }
                int inset = (int)Math.Round(9 * DeviceDpi / 96f);
                var text = new Rectangle(inset, 0, Width - inset * 2, Height);
                if (!Listening) {
                    var edit = new Rectangle(Width - 4 * inset, 0, 4 * inset, Height);
                    TextRenderer.DrawText(g, "\uE70F", PencilFont, edit, Ui.Muted, ShortcutKeys.TextFlags | TextFormatFlags.HorizontalCenter);
                    text.Width = edit.Left - inset;
                }
                TextRenderer.DrawText(g, Text, Font, text, ink, ShortcutKeys.TextFlags);
                if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4), ink, fill);
            }
        }

        sealed class DestinationMap : Panel
        {
            readonly List<Display> displays;
            readonly Display destination;
            internal DestinationMap(List<Display> displays, Display target)
            {
                DoubleBuffered = true; ResizeRedraw = true; TabStop = false; Dock = DockStyle.Fill;
                this.displays = displays; destination = target;
                AccessibleRole = AccessibleRole.Graphic;
                AccessibleName = "Display layout. Destination is Display " + MonitorShortcutPolicy.DisplayNumber(target);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Ui.Card); g.SmoothingMode = SmoothingMode.AntiAlias;
                int step = Math.Max(10, (int)Math.Round(14 * DeviceDpi / 96f));
                using (var dots = new SolidBrush(Ui.Line))
                    for (int x = step / 2; x < Width; x += step) for (int y = step / 2; y < Height; y += step)
                        g.FillEllipse(dots, x, y, 2, 2);
                foreach (var display in displays) {
                    RectangleF bounds = DisplayMap.MapBounds(display, displays, ClientSize);
                    if (bounds.Width < 2 || bounds.Height < 2) continue;
                    bool selected = display == destination;
                    Color outline = selected ? Ui.Accent : Ui.Muted;
                    using (var path = NativeChrome.Rounded(bounds, Math.Min(4f, Math.Min(bounds.Width, bounds.Height) / 2)))
                    using (var fill = new SolidBrush(selected ? Ui.Hover : Ui.Surface))
                    using (var pen = new Pen(outline, selected ? 2f : 1f)) { g.FillPath(fill, path); g.DrawPath(pen, path); }
                    string label = MonitorShortcutPolicy.DisplayNumber(display).ToString();
                    Size text = TextRenderer.MeasureText(label, Font, Size.Empty, ShortcutKeys.TextFlags);
                    if (text.Width > bounds.Width || text.Height > bounds.Height + 1) continue;
                    Color ink = selected ? (SystemInformation.HighContrast ? SystemColors.HighlightText : Ui.Accent) : Ui.Text;
                    TextRenderer.DrawText(g, label, Font, Rectangle.Round(bounds), ink, ShortcutKeys.TextFlags | TextFormatFlags.HorizontalCenter);
                }
            }
        }
    }
}
