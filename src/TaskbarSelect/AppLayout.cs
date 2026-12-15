using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed class SettingsHeading : Label
    {
        const TextFormatFlags HeadingFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;
        readonly string glyph;
        readonly Font headingFont = new Font("Segoe UI", 10, FontStyle.Bold);
        internal SettingsHeading(string glyph)
        {
            this.glyph = glyph;
            Font = headingFont;
            UseMnemonic = false;
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) headingFont.Dispose();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            int inset = 0;
            if (glyph.Length != 0) {
                inset = (int)Math.Round(24 * DeviceDpi / 96f);
                using (var icon = new Font("Segoe MDL2 Assets", 11))
                    TextRenderer.DrawText(e.Graphics, glyph, icon, ClientRectangle, Ui.Accent, HeadingFlags);
            }
            var bounds = new Rectangle(inset, 0, Math.Max(1, Width - inset), Height);
            TextRenderer.DrawText(e.Graphics, Text, Font, bounds, Ui.Text, HeadingFlags);
        }
    }

    // A visual group only. Native child controls still own focus, keyboard input,
    // accessibility and their existing settings handlers.
    internal sealed class SettingsCard : Panel
    {
        internal SettingsCard()
        {
            Dock = DockStyle.Fill;
            Margin = new Padding(0, 0, 0, 12);
            Padding = new Padding(16, 12, 16, 12);
            TabStop = false;
            AccessibleRole = AccessibleRole.Grouping;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? Ui.Background : Parent.BackColor);
            Rectangle bounds = new Rectangle(0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
            if (bounds.Width < 2 || bounds.Height < 2) return;
            if (SystemInformation.HighContrast) {
                using (var fill = new SolidBrush(Ui.Card)) e.Graphics.FillRectangle(fill, bounds);
                using (var line = new Pen(Ui.Line)) e.Graphics.DrawRectangle(line, bounds);
                return;
            }
            float radius = Math.Min(4 * DeviceDpi / 96f, Math.Min(bounds.Width, bounds.Height) / 2f);
            using (var path = Rounded(bounds, radius)) {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var fill = new SolidBrush(Ui.Card)) e.Graphics.FillPath(fill, path);
                using (var line = new Pen(Ui.Line)) e.Graphics.DrawPath(line, path);
            }
        }

        static GraphicsPath Rounded(Rectangle bounds, float radius)
        {
            var path = new GraphicsPath();
            float diameter = Math.Max(1, radius * 2);
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
