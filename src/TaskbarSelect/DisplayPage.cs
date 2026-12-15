using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace TaskbarSelect
{
    // A single native radio group gives keyboard, mouse and accessibility users
    // the same mutually exclusive choice. Only the chrome is custom drawn.
    internal sealed class TaskbarChoice : RadioButton
    {
        internal readonly SetupBar Mode;
        bool hover;

        internal TaskbarChoice(SetupBar mode, string title)
        {
            Mode = mode;
            Text = AccessibleName = title;
            Dock = DockStyle.Fill;
            Margin = new Padding(0, 3, 0, 3);
            AutoSize = false;
            FlatStyle = FlatStyle.Flat;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (Width < 6 || Height < 6) return;
            float scale = DeviceDpi / 96f;
            bool contrast = SystemInformation.HighContrast;
            Color text = contrast ? Checked ? SystemColors.HighlightText : SystemColors.WindowText : Enabled || Checked ? Ui.Text : Ui.Muted;
            Color fill = contrast ? Checked ? SystemColors.Highlight : SystemColors.Window : hover && Enabled ? Ui.Hover : Ui.Surface;
            Color marker = contrast ? text : Checked && Enabled ? Ui.Accent : Ui.Muted;
            Color edge = contrast ? text : Checked || (hover && Enabled) ? marker : Ui.Line;
            g.SmoothingMode = contrast ? SmoothingMode.None : SmoothingMode.AntiAlias;
            using (var path = NativeChrome.Rounded(new RectangleF(1, 1, Width - 3, Height - 3), 5 * scale)) {
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                if (Checked && !contrast) {
                    using (var tint = new SolidBrush(Color.FromArgb(21, marker))) g.FillPath(tint, path);
                }
                using (var pen = new Pen(edge, scale)) g.DrawPath(pen, path);
            }
            float y = Height / 2f;
            if (Width >= 194 * scale) {
                using (var pen = new Pen(marker, 1.25f * scale)) {
                    float x = 14 * scale;
                    g.DrawRectangle(pen, x, y - 6 * scale, 14 * scale, 11 * scale);
                    if (Mode == SetupBar.Windows)
                        g.DrawLine(pen, x, y + 2 * scale, x + 14 * scale, y + 2 * scale);
                    if (Mode == SetupBar.Ghost)
                        g.DrawLine(pen, x + 4 * scale, y + 2 * scale, x + 10 * scale, y + 2 * scale);
                    if (Mode == SetupBar.Hidden) {
                        g.DrawLine(pen, x + 7 * scale, y + 5 * scale, x + 7 * scale, y + 8 * scale);
                        g.DrawLine(pen, x + 3 * scale, y + 8 * scale, x + 11 * scale, y + 8 * scale);
                    }
                }
            }
            float radius = (Checked ? 5.6f : 6.6f) * scale;
            using (var pen = new Pen(marker, (Checked ? 3.9f : 1.25f) * scale))
                g.DrawEllipse(pen, Width - 21 * scale - radius, y - radius, 2 * radius, 2 * radius);
            int start = (int)((Width >= 194 * scale ? 41 : 10) * scale);
            var rect = new Rectangle(start, 0, Math.Max(1, Width - start - (int)(34 * scale)), Height);
            TextRenderer.DrawText(g, Text, Font, rect, text, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4), text, fill);
        }
    }

    internal sealed partial class SettingsForm
    {
        readonly Label connected = Ui.Label(""), model = Ui.Label(""), modeHelp = Ui.Label("");
        readonly TaskbarChoice[] choices = {
            new TaskbarChoice(SetupBar.Windows, "Windows taskbar"),
            new TaskbarChoice(SetupBar.Ghost, "Ghost Bar"),
            new TaskbarChoice(SetupBar.Hidden, "Hidden")
        };

        void SetDisplayColors()
        {
            model.ForeColor = connected.ForeColor = monitorDetail.ForeColor = modeHelp.ForeColor = Ui.Muted;
        }

        Control BuildDisplayPage(TabPage viewport)
        {
            var page = Table(1);
            page.Padding = new Padding(12, 8, 12, 0);
            // Use the available height before falling back to scrolling. The
            // native size limits scale with the form on a monitor DPI change.
            page.MinimumSize = new Size(0, 452);
            page.MaximumSize = new Size(0, 566);
            viewport.AutoScrollMinSize = page.MinimumSize;
            page.SizeChanged += delegate {
                if (viewport.AutoScrollMinSize != page.MinimumSize) viewport.AutoScrollMinSize = page.MinimumSize;
            };
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 142));
            var monitorCard = new SettingsCard { AccessibleName = "Display layout", Padding = new Padding(2) };
            var split = Table(3);
            split.ColumnStyles[0].Width = 54;
            split.ColumnStyles[1] = new ColumnStyle(SizeType.Absolute, 1);
            split.ColumnStyles[2].Width = 46;
            split.Controls.Add(BuildDisplayLayout(), 0, 0);
            split.Controls.Add(new SectionRule(), 1, 0);
            split.Controls.Add(BuildDisplayOptions(), 2, 0);
            monitorCard.Controls.Add(split);
            page.Controls.Add(monitorCard, 0, 0);
            page.Controls.Add(BuildGlobalOptions(), 0, 1);
            return page;
        }

        Control BuildDisplayLayout()
        {
            var area = Table(1);
            area.Padding = new Padding(14, 10, 14, 13);
            area.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            area.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            area.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            area.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            var heading = Table(2);
            var title = Ui.Label("Display layout");
            title.Font = new Font(Font, FontStyle.Bold);
            title.Margin = connected.Margin = Padding.Empty;
            connected.TextAlign = ContentAlignment.MiddleRight;
            connected.Font = new Font(Font.FontFamily, 9f);
            heading.Controls.Add(title, 0, 0);
            heading.Controls.Add(connected, 1, 0);
            area.Controls.Add(heading, 0, 0);
            map.Margin = Padding.Empty;
            map.AccessibleName = "Select a display";
            area.Controls.Add(map, 0, 1);
            monitorDetail.Margin = Padding.Empty;
            monitorDetail.Font = new Font(Font.FontFamily, 9f);
            area.Controls.Add(monitorDetail, 0, 2);

            var tools = Table(3);
            var identify = Ui.Button("Identify", null, delegate { DisplayIdentifier.Show(controller.Displays); });
            refreshDisplays = Ui.Button("Refresh", "refresh-cw", delegate {
                if (controller.ExitRecoveryPending) return;
                Run(delegate { controller.RefreshDisplayIdentity = true; controller.Refresh(true); });
            });
            var setup = Ui.Button("Quick setup", null, delegate { ShowQuickSetup(); });
            Describe(identify, "Show each screen's Windows display number.");
            Describe(refreshDisplays, "Recheck displays, taskbars and usable space. Retry any pending restoration without resetting Windows request limits.");
            Describe(setup, "Review your layout and practice moving windows.");
            var toolsList = new[] { identify, refreshDisplays, setup };
            for (int i = 0; i < toolsList.Length; i++) {
                Button button = toolsList[i];
                button.AutoSize = false;
                button.Dock = DockStyle.Fill;
                button.Padding = Padding.Empty;
                button.Margin = new Padding(i == 0 ? 0 : 3, 0, i == 2 ? 0 : 3, 0);
                button.Font = new Font(Font.FontFamily, 9.5f);
                tools.Controls.Add(button, i, 0);
            }
            area.Controls.Add(tools, 0, 3);
            return area;
        }

        Control BuildDisplayOptions()
        {
            var options = Table(1);
            options.Padding = new Padding(16, 12, 16, 12);
            options.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            options.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            monitorName.Font = new Font(Font.FontFamily, 13, FontStyle.Bold);
            monitorName.Margin = model.Margin = modeHelp.Margin = Padding.Empty;
            model.Font = new Font(Font.FontFamily, 9.5f);
            model.TextAlign = ContentAlignment.TopLeft;
            options.Controls.Add(monitorName, 0, 0);
            options.Controls.Add(model, 0, 1);
            for (int i = 0; i < choices.Length; i++) {
                var choice = choices[i];
                choice.Font = new Font(Font.FontFamily, 9.75f, FontStyle.Bold);
                choice.TabIndex = i;
                Describe(choice, ModeHint(choice.Mode));
                choice.Click += ChooseTaskbar;
                options.RowStyles.Add(new RowStyle(SizeType.Percent, 22));
                options.Controls.Add(choice, 0, i + 2);
            }
            options.RowStyles.Add(new RowStyle(SizeType.Percent, 34));
            modeHelp.Font = new Font(Font.FontFamily, 9.5f);
            modeHelp.Margin = new Padding(0, 6, 0, 0);
            modeHelp.TextAlign = ContentAlignment.TopLeft;
            options.Controls.Add(modeHelp, 0, 5);
            Describe(nickname, "A local label for this display. It does not rename the monitor in Windows.");
            nickname.AccessibleName = "Nickname";
            options.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            options.Controls.Add(BoundedFieldRow("Nickname", CreateInfoMarker("Nickname", tips.GetToolTip(nickname)), nickname, 105, 360), 0, 6);
            return options;
        }

        Control BuildGlobalOptions()
        {
            var card = new SettingsCard { AccessibleName = "All displays" };
            var options = Table(1);
            var heading = Ui.Label("All displays");
            heading.Font = new Font(Font, FontStyle.Bold);
            heading.Margin = moveWindows.Margin = Padding.Empty;
            options.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            options.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            options.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            options.Controls.Add(heading, 0, 0);
            Describe(moveWindows, "Move a window to the monitor whose taskbar button you click. Fullscreen movement requires the opt-in under Shortcuts.");
            options.Controls.Add(moveWindows, 0, 1);
            windowSizing.Items.AddRange(new object[] { "Keep window size", "Keep relative size and position" });
            Describe(windowSizing, WindowSizingHelp);
            var sizing = WindowSizingRow(windowSizing, CreateInfoMarker("Window sizing", WindowSizingHelp));
            sizing.GetControlFromPosition(1, 0).Anchor = AnchorStyles.Top | AnchorStyles.Right;
            options.Controls.Add(sizing, 0, 2);
            card.Controls.Add(options);
            return card;
        }

        static string ModeHint(SetupBar bar)
        {
            switch (bar) {
                case SetupBar.Ghost: return "Hover at the bottom center to show your apps. Move away to hide them.";
                case SetupBar.Hidden: return "Hide the Windows taskbar on this display and leave the bottom edge clear.";
                default: return "Use the regular Windows taskbar on this display.";
            }
        }

        void ChooseTaskbar(object sender, EventArgs args)
        {
            var button = (TaskbarChoice)sender;
            var display = map.Selected;
            if (reading || !button.Enabled || !button.Checked) return;
            if (!CanEditBar(display)) { Populate(); return; }
            var selection = new SetupDisplay(display, controller.Settings) { Choice = button.Mode };
            if (selection.Choice != selection.Original)
                Change(next => selection.Apply(next, controller.Displays), "Taskbar mode");
            if (button.Mode == SetupBar.Ghost) map.PreviewGhost();
        }

        bool CanEditBar(Display display)
        {
            return display != null && !controller.ExitRecoveryPending && !controller.LayoutRecoveryPending &&
                (!controller.DesktopRuntime || !controller.RefreshDisplayIdentity) &&
                controller.Displays.Contains(display) && SetupDisplay.Editable(display, controller.Displays);
        }

        void ReadSelected()
        {
            var display = map.Selected;
            connected.Text = controller.Displays.Count + " connected";
            bool known = display != null && !String.IsNullOrWhiteSpace(display.Identity) &&
                controller.Displays.Count(d => d.Identity == display.Identity) == 1;
            string alias;
            nickname.Enabled = known;
            nickname.Text = known && controller.Settings.MonitorAliases.TryGetValue(display.Identity, out alias) ? alias : "";
            monitorName.Text = display == null ? "No displays available" :
                display.Device.Replace(@"\\.\DISPLAY", "Display ") + (display.Primary ? "  ·  Main" : "");
            model.Text = display == null ? "" : display.Name + "  ·  " + display.Width + " × " + display.Height;
            Describe(model, model.Text);
            SetupBar mode = known ? SetupDisplay.Mode(display, controller.Settings) : SetupBar.Windows;
            foreach (var choice in choices)
                choice.Checked = display != null && (known || display.Primary) && choice.Mode == mode;
            string hint = display == null ? "Select Refresh to check for displays." :
                display.Primary ? "The main taskbar stays visible. Select a secondary display to change its taskbar." :
                !known ? "Windows could not identify this display reliably. Select Refresh to check again." : ModeHint(mode);
            modeHelp.Text = hint;
            Describe(monitorName, hint);
            UpdateDisplayStatus();
        }

        void UpdateDisplayStatus()
        {
            var display = map.Selected;
            bool editable = CanEditBar(display);
            foreach (var choice in choices) choice.Enabled = editable;
            if (display == null) {
                monitorDetail.Text = "";
                Describe(monitorDetail, "");
                return;
            }
            var state = controller.DisplayStatus(display);
            monitorDetail.Text = state.AppliedMode.HasValue && !state.NeedsAttention ?
                "Select a display to change its taskbar." : state.Summary;
            monitorDetail.ForeColor = state.NeedsAttention ? Ui.Text : Ui.Muted;
            Describe(monitorDetail, state.Description + " " + display.Label + ", " + display.Width + " × " + display.Height + ".");
        }
    }
}
