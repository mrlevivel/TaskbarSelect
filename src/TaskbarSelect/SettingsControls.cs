using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal static class Ui
    {
        internal static readonly bool Dark = ReadDark();

        // Scale positive layout measurements from 96 DPI, keeping thin strokes visible.
        internal static int Pixels(int logical, int dpi) { return Math.Max(1, (logical * dpi + 48) / 96); }

        internal static Color Background { get { return SystemInformation.HighContrast ? SystemColors.Window : Dark ? Color.FromArgb(25, 27, 31) : Color.FromArgb(246, 248, 250); } }
        internal static Color Card { get { return SystemInformation.HighContrast ? SystemColors.Window : Dark ? Color.FromArgb(31, 34, 39) : Color.White; } }
        internal static Color Surface { get { return SystemInformation.HighContrast ? SystemColors.Window : Dark ? Color.FromArgb(35, 39, 45) : Color.FromArgb(248, 250, 252); } }
        internal static Color Hover { get { return SystemInformation.HighContrast ? SystemColors.Highlight : Dark ? Color.FromArgb(43, 48, 55) : Color.FromArgb(234, 240, 245); } }
        internal static Color Text { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Dark ? Color.FromArgb(235, 239, 244) : Color.FromArgb(32, 39, 48); } }
        internal static Color Muted { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Dark ? Color.FromArgb(167, 177, 189) : Color.FromArgb(93, 107, 124); } }
        internal static Color Line { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Dark ? Color.FromArgb(57, 63, 72) : Color.FromArgb(216, 223, 232); } }
        static string accentPreset = "Original";
        internal static Color Accent { get { return SystemInformation.HighContrast ? SystemColors.Highlight : FocusAppearance.ControlAccent(accentPreset, Dark); } }
        // Only the live app controller applies this. Constructing a hidden form/test controller
        // must not change the palette of other windows or fixtures in the same process.
        internal static bool ApplyAccent(string preset)
        {
            string next = FocusAppearance.NormalizeAccent(preset);
            if (next == accentPreset) return false;
            accentPreset = next; return true;
        }
        static bool ReadDark()
        {
            try { using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return key != null && Object.Equals(key.GetValue("AppsUseLightTheme"), 0); }
            catch (System.Security.SecurityException) { return false; }
        }
        internal static Label Label(string text, int height = 26)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, Height = height, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
        }
        internal static Button Button(string text, string icon, EventHandler action, int iconSize = 18)
        {
            var button = new AppButton { Text = text, AutoSize = true, MinimumSize = new Size(36, 34), Height = 34,
                FlatStyle = FlatStyle.Flat, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(4, 0, 0, 0),
                TextImageRelation = TextImageRelation.ImageBeforeText, UseVisualStyleBackColor = false, BackColor = Surface };
            button.FlatAppearance.BorderColor = Line;
            button.FlatAppearance.MouseOverBackColor = Hover;
            button.FlatAppearance.MouseDownBackColor = Hover;
            if (icon != null) {
                SetIcon(button, icon, iconSize);
                button.Disposed += delegate { if (button.Image != null) button.Image.Dispose(); };
            }
            button.Click += action;
            return button;
        }
        internal static void SetIcon(Button button, string name, int size = 18)
        {
            var appButton = button as AppButton;
            bool darkSurface = ToolbarDarkSurface;
            if (Object.Equals(button.Tag, name) && (appButton == null || appButton.IconOnDarkSurface == darkSurface)) return;
            var image = LoadToolbarIcon(name, size, darkSurface);
            if (image == null) return;
            var previous = button.Image;
            button.Image = image; button.Tag = name;
            if (appButton != null) appButton.IconOnDarkSurface = darkSurface;
            if (previous != null) previous.Dispose();
        }
        internal static bool ToolbarDarkSurface { get { return SystemInformation.HighContrast ? SystemColors.Window.GetBrightness() < 0.5f : Dark; } }
        internal static Bitmap LoadToolbarIcon(string name, int size)
        { return LoadToolbarIcon(name, size, ToolbarDarkSurface); }
        static Bitmap LoadToolbarIcon(string name, int size, bool darkSurface)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("TaskbarSelect.Toolbar." + name + "-" + (darkSurface ? "dark" : "light") + ".png")) {
                if (stream == null) return null;
                using (var image = Image.FromStream(stream)) return new Bitmap(image, size, size);
            }
        }
        internal static void Theme(Control root)
        {
            Theme(root, root.Parent is SettingsCard);
        }
        static void Theme(Control root, bool inCard)
        {
            inCard = inCard || root is SettingsCard;
            root.ForeColor = root is SectionHeader ? Muted : Text;
            if (!(root is Button) && !(root is DisplayMap) && !(root is FieldFrame) && !(root is SectionRule)) root.BackColor = inCard ? Card : Background;
            if (root is TextBox || root is ListView || root is ThemedComboBox || root is NumericUpDown || root is FieldFrame) root.BackColor = Surface;
            if (root is SectionRule) root.BackColor = Line;
            var button = root as AppButton;
            if (button != null) {
                button.BackColor = Surface;
                button.FlatAppearance.BorderColor = Line;
                button.FlatAppearance.MouseOverBackColor = Hover;
                button.FlatAppearance.MouseDownBackColor = Hover;
                string icon = button.Tag as string;
                if (icon != null && button.Image != null) SetIcon(button, icon, button.Image.Width);
            }
            NativeChrome.ApplyTheme(root);
            foreach (Control child in root.Controls) Theme(child, inCard);
            var numeric = root as ThemedNumericUpDown;
            if (numeric != null) numeric.RefreshChrome();
        }
    }

    internal sealed class SectionHeader : Label
    {
        internal SectionHeader(string text)
        {
            Text = text; Dock = DockStyle.Fill; Margin = Padding.Empty; TextAlign = ContentAlignment.MiddleLeft; UseMnemonic = false;
            Font = new Font("Segoe UI", 9, FontStyle.Bold); ForeColor = Ui.Muted; AccessibleName = text;
        }
    }

    internal sealed class SectionRule : Panel
    {
        internal SectionRule() { Dock = DockStyle.Fill; Margin = Padding.Empty; BackColor = Ui.Line; }
    }

    internal sealed class ThemedTabControl : TabControl
    {
        int hovered = -1;
        internal ThemedTabControl()
        {
            Appearance = TabAppearance.Normal; SizeMode = TabSizeMode.Fixed;
            ItemSize = SettingsForm.TabItemSize(DeviceDpi);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            ItemSize = SettingsForm.TabItemSize(DeviceDpi);
            Invalidate();
        }
        protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int next = -1;
            for (int i = 0; i < TabCount; i++) if (GetTabRect(i).Contains(e.Location)) { next = i; break; }
            if (next != hovered) { hovered = next; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = -1; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Ui.Background);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (TabCount == 0) return;
            int separator = GetTabRect(0).Bottom;
            using (var line = new Pen(Ui.Line))
                e.Graphics.DrawLine(line, 0, separator, Width - 1, separator);
            for (int index = 0; index < TabCount; index++) {
                Rectangle bounds = GetTabRect(index);
                bool selected = index == SelectedIndex;
                Rectangle face = Rectangle.Inflate(bounds, -2, 0);
                if (selected || hovered == index) {
                    using (var path = NativeChrome.Rounded(face, Math.Max(1, 3 * DeviceDpi / 96f)))
                    using (var fill = new SolidBrush(selected ? Ui.Card : Ui.Hover)) e.Graphics.FillPath(fill, path);
                }
                if (selected) using (var accent = new SolidBrush(Ui.Accent))
                    e.Graphics.FillRectangle(accent, bounds.Left + 12, bounds.Bottom - Math.Max(2, (int)Math.Ceiling(2 * DeviceDpi / 96f)), bounds.Width - 24, Math.Max(2, (int)Math.Ceiling(2 * DeviceDpi / 96f)));
                Color text = SystemInformation.HighContrast && hovered == index && !selected ? SystemColors.HighlightText : selected ? Ui.Text : Ui.Muted;
                TextRenderer.DrawText(e.Graphics, TabPages[index].Text, Font, bounds, text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                if (selected && Focused && ShowFocusCues)
                    ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(bounds, -5, -5));
            }
        }
    }

    internal sealed class ThemedComboBox : ComboBox
    {
        readonly bool arrowOnly;
        internal ThemedComboBox() : this(false) { }
        internal ThemedComboBox(bool arrowOnly)
        {
            this.arrowOnly = arrowOnly;
            DropDownStyle = ComboBoxStyle.DropDownList; FlatStyle = FlatStyle.Flat;
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = Math.Max(20, Font.Height + 6);
        }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); ItemHeight = Math.Max(20, Font.Height + (int)Math.Ceiling(6 * DeviceDpi / 96f)); }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            bool selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            Color background = selected ? Ui.Hover : Ui.Surface;
            Color foreground = !Enabled ? Ui.Muted : SystemInformation.HighContrast && selected ? SystemColors.HighlightText : Ui.Text;
            using (var fill = new SolidBrush(background)) e.Graphics.FillRectangle(fill, e.Bounds);
            string value = e.Index >= 0 && e.Index < Items.Count ? GetItemText(Items[e.Index]) : Text;
            Rectangle text = e.Bounds; text.X += (int)Math.Ceiling(8 * DeviceDpi / 96f); text.Width = Math.Max(1, text.Width - (int)Math.Ceiling(12 * DeviceDpi / 96f));
            TextRenderer.DrawText(e.Graphics, value, Font, text, foreground, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if ((e.State & DrawItemState.Focus) != 0 && ShowFocusCues) e.DrawFocusRectangle();
        }
        protected override void WndProc(ref Message m)
        {
            if ((m.Msg == 0x0317 || m.Msg == 0x0318) && m.WParam != IntPtr.Zero) {
                // Native owner drawing can omit the selected item for an
                // off-screen WM_PRINT. Render our closed value into the supplied
                // DC as well as its chrome; no screen DC or focus change needed.
                using (var graphics = Graphics.FromHdc(m.WParam)) PaintClosed(graphics);
                m.Result = IntPtr.Zero; return;
            }
            base.WndProc(ref m);
            if (IsHandleCreated && (m.Msg == 0x000F || m.Msg == 0x0085 || m.Msg == 0x0007 || m.Msg == 0x0008)) {
                using (var graphics = Graphics.FromHwnd(Handle)) PaintClosed(graphics);
            }
        }
        internal void PaintClosed(Graphics graphics)
        {
            using (var fill = new SolidBrush(Ui.Surface)) graphics.FillRectangle(fill, ClientRectangle);
            int inset = (int)Math.Ceiling(8 * DeviceDpi / 96f);
            int arrowWidth = (int)Math.Ceiling(22 * DeviceDpi / 96f);
            Rectangle text = new Rectangle(inset, 1, Math.Max(1, Width - inset - arrowWidth - 2), Math.Max(1, Height - 2));
            string value = SelectedIndex >= 0 && SelectedIndex < Items.Count ? GetItemText(Items[SelectedIndex]) : Text;
            if (!arrowOnly)
                TextRenderer.DrawText(graphics, value, Font, text, Enabled ? Ui.Text : Ui.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            PaintChrome(graphics);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(graphics,
                arrowOnly ? Rectangle.Inflate(ClientRectangle, -3, -3) : Rectangle.Inflate(text, -1, -2), Ui.Text, Ui.Surface);
        }
        internal void PaintChrome(Graphics graphics)
        {
            int borderWidth = Math.Max(1, (int)Math.Ceiling(DeviceDpi / 96f));
            int arrowWidth = arrowOnly ? Width : (int)Math.Ceiling(22 * DeviceDpi / 96f);
            Rectangle arrow = new Rectangle(Math.Max(1, Width - arrowWidth), 1, Math.Min(arrowWidth - 1, Width - 2), Math.Max(1, Height - 2));
            using (var fill = new SolidBrush(Ui.Surface)) graphics.FillRectangle(fill, arrow);
            using (var line = new Pen(Focused ? Ui.Accent : Ui.Line)) {
                for (int inset = 0; inset < borderWidth; inset++)
                    graphics.DrawRectangle(line, inset, inset, Width - 1 - inset * 2, Height - 1 - inset * 2);
            }
            int centerX = arrow.Left + arrow.Width / 2, centerY = arrow.Top + arrow.Height / 2;
            int halfWidth = (int)Math.Round(4 * DeviceDpi / 96f, MidpointRounding.AwayFromZero);
            int rise = (int)Math.Round(2 * DeviceDpi / 96f, MidpointRounding.AwayFromZero);
            using (var chevron = new Pen(Ui.Muted, Math.Max(1, DeviceDpi / 96f))) {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.DrawLines(chevron, new[] {
                    new Point(centerX - halfWidth, centerY - rise),
                    new Point(centerX, centerY + rise),
                    new Point(centerX + halfWidth, centerY - rise)
                });
            }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    }

    internal sealed class FieldFrame : Panel
    {
        internal FieldFrame(Control input)
        {
            BackColor = Ui.Surface; Padding = input is ThemedComboBox ? Padding.Empty : new Padding(8, 2, 8, 2);
            Height = Math.Max(30, input.PreferredSize.Height + Padding.Vertical + 2);
            TabStop = false;
            input.Dock = DockStyle.Fill; input.Margin = Padding.Empty;
            Controls.Add(input);
            input.Enter += delegate { Invalidate(); };
            input.Leave += delegate { Invalidate(); };
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            int required = Controls.Count == 0 ? 0 : Controls[0].PreferredSize.Height + Padding.Vertical + 2;
            if (Height < required) Height = required;
            base.OnLayout(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!(Controls.Count > 0 && Controls[0] is ThemedComboBox))
                using (var pen = new Pen(ContainsFocus ? Ui.Accent : Ui.Line))
                    e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    internal class ToggleSwitch : CheckBox
    {
        bool busy;
        internal bool SwitchOnRight;
        // Keep the native checkbox enabled (and focused) while an asynchronous
        // operation owns it. Disabling a focused WinForms control selects the
        // next editor, which can start an unrelated preview or consume typing.
        internal bool Busy
        {
            get { return busy; }
            set {
                if (busy == value) return;
                busy = value; AutoCheck = !value; Invalidate();
                if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
            }
        }
        internal ToggleSwitch(string text)
        {
            Text = text; AutoSize = false; Dock = DockStyle.Fill; Height = 40;
            AccessibleName = text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        internal void FitText()
        {
            if (SwitchOnRight) return;
            float scale = DeviceDpi / 96f;
            int labelWidth = TextRenderer.MeasureText(Text, Font, new Size(Int32.MaxValue, Height),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            Width = (int)Math.Ceiling(50 * scale) + labelWidth + (int)Math.Ceiling(8 * scale);
        }
        internal Rectangle TextBounds {
            get {
                float scale = DeviceDpi / 96f;
                int left = (int)(38 * scale) + (int)(12 * scale);
                return new Rectangle(SwitchOnRight ? 0 : left, 0, Math.Max(1, Width - left), Height);
            }
        }
        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (Parent != null) FitText();
        }
        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (Parent != null) FitText();
        }
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            FitText();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            bool interactive = Enabled && !Busy;
            float scale = DeviceDpi / 96f;
            int w = (int)(38 * scale), h = (int)(20 * scale), y = (Height - h) / 2;
            int x = SwitchOnRight ? Math.Max(0, Width - w - 1) : 0;
            using (var path = NativeChrome.Rounded(new RectangleF(x, y, w, h), h / 2f)) {
                Color track = interactive && Checked ? Ui.Accent : Ui.Line;
                using (var fill = new SolidBrush(track)) e.Graphics.FillPath(fill, path);
                if (SystemInformation.HighContrast) using (var border = new Pen(SystemColors.WindowText)) e.Graphics.DrawPath(border, path);
            }
            int inset = (int)(3 * scale), size = h - 2 * inset;
            Color thumb = SystemInformation.HighContrast ? (Checked && interactive ? SystemColors.HighlightText : SystemColors.Window) : Checked && interactive ? Ui.Background : Ui.Text;
            using (var fill = new SolidBrush(thumb))
                e.Graphics.FillEllipse(fill, x + (Checked ? w - inset - size : inset), y + inset, size, size);
            DrawCaption(e.Graphics, interactive);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle, Ui.Text, BackColor);
        }
        protected virtual void DrawCaption(Graphics graphics, bool interactive)
        {
            TextRenderer.DrawText(graphics, Text, Font, TextBounds, interactive ? Ui.Text : Ui.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
        protected override void OnClick(EventArgs e) { if (!Busy) base.OnClick(e); }
        protected override AccessibleObject CreateAccessibilityInstance() { return new BusyToggleAccessibleObject(this); }
        sealed class BusyToggleAccessibleObject : CheckBoxAccessibleObject
        {
            readonly ToggleSwitch owner;
            internal BusyToggleAccessibleObject(ToggleSwitch owner) : base(owner) { this.owner = owner; }
            public override AccessibleStates State { get { return base.State | (owner.Busy ? AccessibleStates.Busy | AccessibleStates.ReadOnly : AccessibleStates.None); } }
            public override string DefaultAction { get { return owner.Busy ? "" : base.DefaultAction; } }
            public override void DoDefaultAction() { if (!owner.Busy && owner.Enabled) base.DoDefaultAction(); }
        }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }
}
