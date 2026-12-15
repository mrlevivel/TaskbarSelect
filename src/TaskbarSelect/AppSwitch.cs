using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TaskbarSelect
{
    // Keep a real checkbox per result so a keyboard or a screen reader can
    // operate the whole row. Only a persisted AppRule changes Checked.
    internal sealed class AppSwitch : ToggleSwitch
    {
        const TextFormatFlags Flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        readonly Font nameFont, detailFont;
        internal ExclusionApp App { get; private set; }
        internal Bitmap AppIcon;
        string detail;

        internal AppSwitch(Font nameFont, Font detailFont) : base("")
        {
            this.nameFont = nameFont;
            this.detailFont = detailFont;
            Dock = DockStyle.None;
            SwitchOnRight = true;
            AutoCheck = false;
            UseMnemonic = false;
            BackColor = Ui.Card;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        internal void Bind(ExclusionApp app, bool searching, ToolTip tips)
        {
            bool available = app.Key.Length != 0;
            App = app;
            Text = app.Name; detail = app.Detail(searching);
            Enabled = TabStop = available;
            Checked = app.Excluded;
            AccessibleRole = available ? AccessibleRole.CheckButton : AccessibleRole.StaticText;
            AccessibleName = available ? "Exclude " + app.Name : app.Name;
            AccessibleDescription = available ?
                (detail.Length == 0 ? "" : detail + ". ") + "Excludes all windows of this app from movement and Ghost Bar." :
                "This shortcut uses a launcher. Open the app and select Refresh to identify its window.";
            tips.SetToolTip(this, available ? app.Name + (app.Identity.Length == 0 ? "" : Environment.NewLine + app.Identity) : AccessibleDescription);
            Invalidate();
        }
        protected override void OnMouseEnter(EventArgs e)
        {
            if (!SystemInformation.HighContrast) BackColor = Ui.Hover;
            base.OnMouseEnter(e);
        }
        protected override void OnMouseLeave(EventArgs e) { BackColor = Ui.Card; base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (App == null) return;
            if (App.Key.Length != 0) base.OnPaint(e);
            else { e.Graphics.Clear(Ui.Card); DrawCaption(e.Graphics, false); }
            if (TabIndex > 0) using (var line = new Pen(Ui.Line)) e.Graphics.DrawLine(line, 0, 0, Width, 0);
        }
        int D(int value) { return Ui.Pixels(value, DeviceDpi); }
        protected override void DrawCaption(Graphics graphics, bool interactive)
        {
            int size = D(30), left = D(43);
            var icon = new Rectangle(D(1), (Height - size) / 2, size, size);
            if (AppIcon != null) {
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(AppIcon, icon);
            } else {
                using (var outline = new Pen(Ui.Muted, D(1))) {
                    icon.Inflate(-D(4), -D(6));
                    graphics.DrawRectangle(outline, icon);
                    graphics.DrawLine(outline, icon.Left, icon.Top + D(5), icon.Right, icon.Top + D(5));
                }
            }
            int right = interactive ? TextBounds.Right : Width;
            string status = !interactive ? "Open the app, then refresh" : Checked ? "Excluded" : "Default";
            int statusWidth = Math.Min(Width / 2, TextRenderer.MeasureText(graphics, status, Font,
                new Size(Int32.MaxValue, Height), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width + D(4));
            int width = Math.Max(1, right - statusWidth - D(15) - left);
            int sub = detail.Length == 0 ? 0 : detailFont.Height + D(2);
            int y = (Height - nameFont.Height - sub) / 2;
            TextRenderer.DrawText(graphics, App.Name, nameFont, new Rectangle(left, y, width, nameFont.Height), Ui.Text, Flags);
            if (sub > 0) TextRenderer.DrawText(graphics, detail, detailFont,
                new Rectangle(left, y + nameFont.Height, width, sub), Ui.Muted, Flags);
            TextRenderer.DrawText(graphics, status, Font, new Rectangle(right - statusWidth, 0, statusWidth, Height),
                Checked ? Ui.Text : Ui.Muted, Flags | TextFormatFlags.Right);
        }
    }

    internal sealed class AppSearchBox : Panel
    {
        readonly Label hint = new Label { Text = "Search installed apps", UseMnemonic = false,
            TextAlign = ContentAlignment.MiddleLeft, AccessibleRole = AccessibleRole.None };
        internal readonly TextBox Input = new TextBox { AccessibleName = "Search installed apps", MaxLength = 100,
            AccessibleDescription = "Search running, installed and excluded apps. Escape clears the search.",
            TabIndex = 0, BorderStyle = BorderStyle.None };
        internal readonly Button Clear = new Button { Text = "\u00d7", AccessibleName = "Clear search", TabIndex = 1,
            AccessibleDescription = "Return to running and saved apps.", FlatStyle = FlatStyle.Flat, Visible = false };
        internal AppSearchBox()
        {
            DoubleBuffered = true; ResizeRedraw = true;
            TabStop = false;
            Clear.FlatAppearance.BorderSize = 0;
            Controls.AddRange(new Control[] { Input, Clear });
            Input.Controls.Add(hint);
            // The standard Windows cue banner has very low contrast on dark
            // backgrounds. Keep the hint separate from the actual search text.
            hint.MouseDown += delegate { Input.Focus(); };
            Input.TextChanged += delegate { Clear.Visible = Input.TextLength > 0; RefreshHint(); };
            Input.GotFocus += delegate { RefreshHint(); };
            Input.LostFocus += delegate { RefreshHint(); };
            Clear.Click += delegate { Input.Focus(); Input.Clear(); };
            MouseDown += delegate { Input.Focus(); };
        }
        void RefreshHint()
        {
            hint.Visible = !Input.Focused && Input.TextLength == 0;
            Invalidate();
        }
        internal void RefreshColors()
        {
            Input.BackColor = hint.BackColor = Clear.BackColor = BackColor = Ui.Surface;
            hint.ForeColor = Ui.Muted;
            Input.ForeColor = Ui.Text;
            Clear.FlatAppearance.MouseOverBackColor = Ui.Hover;
            Clear.ForeColor = Ui.Text;
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Input == null || Clear == null) return;
            Input.SetBounds(Height, (Height - Input.PreferredHeight) / 2, Math.Max(1, Width - 2 * Height), Input.PreferredHeight);
            hint.SetBounds(0, 0, Input.ClientSize.Width, Input.ClientSize.Height);
            Clear.SetBounds(Width - Height + 2, 2, Math.Max(1, Height - 4), Math.Max(1, Height - 4));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int size = Math.Max(8, Height * 4 / 10), inset = (Height - size) / 2;
            GhostSearchPopup.DrawSearchIcon(e.Graphics, new Rectangle(inset, inset, size, size), Input.Focused ? Ui.Accent : Ui.Muted, DeviceDpi);
            using (var line = new Pen(Ui.Line)) e.Graphics.DrawRectangle(line, 0, 0, Width - 1, Height - 1);
            using (var line = new Pen(Input.Focused ? Ui.Accent : Ui.Muted, Input.Focused ? 3 : 1))
                e.Graphics.DrawLine(line, 0, Height - 1, Width, Height - 1);
        }
    }
}
