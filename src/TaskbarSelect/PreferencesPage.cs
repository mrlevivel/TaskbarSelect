using System;
using System.Drawing;
using System.Windows.Forms;

namespace TaskbarSelect
{
    internal sealed class PreferencesPage : Panel
    {
        readonly SettingsCard startup = Card("Startup", 0), permissions = Card("Administrator windows", 1),
            sensitivity = Card("Ghost Bar sensitivity", 2), about = Card("About Taskbar Select", 3);
        readonly Label startupHeading = new SettingsHeading("\uE7E8") { Text = "Startup" };
        readonly SectionRule startupDivider = new SectionRule(), aboutDivider = new SectionRule();
        internal readonly SettingsLink StartupApps = new SettingsLink("Startup apps", "\uE8A7", true);
        internal readonly ToggleSwitch Startup = new ToggleSwitch("Start with Windows");
        internal readonly ToggleSwitch StartMinimized = new ToggleSwitch("Start minimized to tray");
        readonly Label loginHint = Ui.Label("Run quietly in the tray at sign-in.");
        readonly Label trayHint = Ui.Label("Keep Settings closed when you open the app yourself.");

        readonly Panel adminHead = new Panel { TabStop = false };
        readonly Label shield = new SettingsHeading("\uEA18");
        internal readonly ToggleSwitch Administrator = new ToggleSwitch("Administrator support");
        internal readonly Label Status = Ui.Label(""), Detail = Ui.Label("");
        readonly Label state = Ui.Label("Off");
        readonly Label explanation = Ui.Label("Move and focus windows that run as administrator, such as Task Manager.");
        readonly Label reminder = Ui.Label("");
        readonly SettingsLink approval = new SettingsLink("How approval works", "\uE76C", true);
        bool expanded, normal;

        readonly Label sensitivityHeading = new SettingsHeading("\uE7F4") { Text = "Ghost Bar sensitivity" };
        internal readonly SettingsLink Reset = new SettingsLink("Use defaults", "\uE777");
        readonly SettingsLink play = new SettingsLink("Try it", "\uE768");
        readonly Label caption = Ui.Label("Bottom center");
        readonly Label hint = Ui.Label("Ghost Bar opens when your pointer rests in the highlighted area.");
        readonly Label defaults = Ui.Label("Defaults: 480 px wide, 6 px high, 100 ms.");
        internal readonly GhostBarSettingsPreview Preview = new GhostBarSettingsPreview();
        internal readonly SensitivityRow ActivationWidth, ActivationHeight, HoverDelay;
        readonly SensitivityRow[] rows;

        readonly Label title = new SettingsHeading("\uE770") { Text = "Taskbar Select" };
        readonly Label version = Ui.Label(Application.ProductVersion);
        readonly Label updates = Ui.Label("Updates are checked only when you ask.");
        internal readonly Button CheckUpdates = Ui.Button("Check for updates", "refresh-cw", null);
        internal readonly SettingsLink Windows = new SettingsLink("Windows taskbar settings", "\uE713", false, false);
        internal readonly SettingsLink GitHub = new SettingsLink("GitHub repository", "\uE943", false, false);
        internal readonly SettingsLink Diagnostics = new SettingsLink("Copy diagnostics", "\uE8C8", false, false);
        internal readonly Label Error = Ui.Label("");
        int dpi = 96;
        bool ready, layingOut;

        static SettingsCard Card(string name, int index)
        {
            return new SettingsCard { AccessibleName = name, TabIndex = index, Dock = DockStyle.None,
                Padding = Padding.Empty, Margin = Padding.Empty };
        }
        static void Add(Control parent, params Control[] items)
        {
            foreach (Control c in items) {
                c.Dock = DockStyle.None;
                c.TabIndex = parent.Controls.Count;
                var label = c as Label;
                if (label != null) label.AutoEllipsis = false;
                var toggle = c as ToggleSwitch;
                if (toggle != null) toggle.SwitchOnRight = true;
                parent.Controls.Add(c);
            }
        }
        internal PreferencesPage(ToolTip tips)
        {
            TabStop = false;
            Dock = DockStyle.Top;
            DoubleBuffered = true;
            AccessibleName = "Settings";
            if (AppProfile.IsTest) loginHint.Text = "The installed app can start quietly at sign-in.";
            Add(startup, startupHeading, StartupApps, Startup, loginHint, startupDivider, StartMinimized, trayHint);
            Add(adminHead, shield, Administrator, state);
            Add(permissions, adminHead, explanation, reminder, approval, Status, Detail);
            Administrator.Font = startupHeading.Font;
            Status.AccessibleName = "Administrator support status";
            Detail.AccessibleName = "Administrator support detail";
            state.TextAlign = ContentAlignment.MiddleRight;
            approval.Click += delegate {
                expanded = !expanded;
                approval.Text = expanded ? "Hide details" : "How approval works";
                approval.Glyph = expanded ? "\uE70E" : "\uE76C";
                PerformLayout();
            };
            ActivationWidth = SettingsForm.GhostBarSensitivityRow(new ThemedNumericUpDown(),
                SettingsForm.CreateInfoMarker("Activation width", SettingsForm.GhostBarWidthHelp, tips), true);
            ActivationHeight = SettingsForm.GhostBarActivationHeightRow(new ThemedNumericUpDown(),
                SettingsForm.CreateInfoMarker("Activation height", SettingsForm.GhostBarHeightHelp, tips));
            HoverDelay = SettingsForm.GhostBarSensitivityRow(new ThemedNumericUpDown(),
                SettingsForm.CreateInfoMarker("Hover delay", SettingsForm.GhostBarDelayHelp, tips), false);
            rows = new[] { ActivationWidth, ActivationHeight, HoverDelay };
            Add(sensitivity, sensitivityHeading, Reset, Preview, play, caption, hint, ActivationWidth, ActivationHeight, HoverDelay, defaults);
            foreach (var row in rows) row.Input.ValueChanged += delegate { RefreshSample(); };
            Reset.AccessibleDescription = "Reset only the Ghost Bar width, height and delay to 480 px, 6 px and 100 ms.";
            play.AccessibleDescription = "Try the chosen delay on this sample screen without opening Ghost Bar on your desktop.";
            tips.SetToolTip(Reset, Reset.AccessibleDescription);
            tips.SetToolTip(play, play.AccessibleDescription);
            tips.SetToolTip(defaults, "Select the width or height number to see the activation area on each enabled display.");
            play.Click += delegate { Preview.Play(); };
            Preview.CaptionChanged += delegate(string value) { caption.Text = value; };
            Add(about, title, version, updates, CheckUpdates, aboutDivider, Windows, GitHub, Diagnostics, Error);
            CheckUpdates.AutoSize = false;
            Controls.AddRange(new Control[] { startup, permissions, sensitivity, about });
            foreach (Control item in new Control[] { Startup, Error, defaults }) {
                item.TextChanged += delegate { PerformLayout(); };
                item.FontChanged += delegate { PerformLayout(); };
            }
            ready = true;
        }
        void RefreshSample()
        {
            Preview.UpdateSample(ActivationWidth.Slider.Current, ActivationHeight.Slider.Current, HoverDelay.Slider.Current);
        }
        internal void SuspendPreview()
        {
            foreach (var row in rows) row.Slider.CancelDrag();
            Preview.Stop();
        }
        internal void RefreshColors()
        {
            foreach (Label l in new[] { loginHint, trayHint, state, reminder, Detail, caption, hint, defaults, version, updates })
                l.ForeColor = Ui.Muted;
            foreach (var row in rows) row.RefreshColors();
            Invalidate(true);
        }
        internal void ShowAdministratorState(string status, string detail, bool ordinary)
        {
            string full = "Administrator support: " + status;
            if (Status.Text == full && Detail.Text == detail && normal == ordinary) return;
            Status.Text = full; Detail.Text = detail;
            normal = ordinary;
            state.Text = ordinary ? status : "";
            reminder.Text = status == "On" ? "Turn this off before installing an update." :
                "Windows may ask for approval for this build.";
            PerformLayout();
        }

        int D(int n) { return Ui.Pixels(n, dpi); }
        int Pad { get { return D(16); } }
        int Gap { get { return D(12); } }
        int Head { get { return Math.Max(D(30), Font.Height + D(10)); } }
        static int Measure(Control c, int width)
        {
            return TextRenderer.MeasureText(c.Text, c.Font, new Size(Math.Max(1, width), Int32.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
        }
        static int TextWidth(Control c) { return TextRenderer.MeasureText(c.Text, c.Font).Width; }
        static int Place(Label label, int x, int y, int width)
        {
            label.SetBounds(x, y, width, Measure(label, width));
            return label.Bottom;
        }
        void Heading(Label label, SettingsLink action, int width)
        {
            int link = action.PreferredWidth;
            label.SetBounds(Pad, Gap, width - link, Head);
            action.SetBounds(Pad + width - link, Gap, link, Head);
        }

        int LayoutStartup(int width)
        {
            Heading(startupHeading, StartupApps, width);
            int y = startupHeading.Bottom + D(5);
            Startup.SetBounds(Pad, y, width, Math.Max(D(24), Measure(Startup, width - D(54)) + D(4)));
            y = Place(loginHint, Pad, Startup.Bottom, width);
            startupDivider.SetBounds(Pad, y + D(9), width, D(1));
            StartMinimized.SetBounds(Pad, startupDivider.Bottom + D(8), width, Math.Max(D(24), Font.Height + D(4)));
            return Place(trayHint, Pad, StartMinimized.Bottom, width) + Pad;
        }
        int LayoutPermissions(int width)
        {
            adminHead.SetBounds(Pad, Gap, width, Head);
            shield.SetBounds(0, 0, D(22), Head);
            Administrator.SetBounds(shield.Right, 0, width - shield.Right, Head);
            int stateWidth = D(40);
            state.SetBounds(width - D(46) - stateWidth, 0, stateWidth, Head);
            state.Visible = normal && state.Left > Administrator.Left + TextWidth(Administrator);
            approval.Visible = normal;
            explanation.Visible = reminder.Visible = normal && !expanded;
            Status.Visible = !normal;
            Detail.Visible = !normal || expanded;
            int y = adminHead.Bottom + D(7);
            if (normal) {
                if (expanded) y = Place(Detail, Pad, y, width);
                else {
                    y = Place(explanation, Pad, y, width);
                    y = Place(reminder, Pad, y + Gap, width);
                }
                approval.SetBounds(Pad, y + D(2), approval.PreferredWidth, Head);
                y = approval.Bottom;
            } else {
                y = Place(Status, Pad, y, width);
                y = Place(Detail, Pad, y + D(6), width);
            }
            return y + Gap;
        }
        int LayoutSensitivity(int width)
        {
            Heading(sensitivityHeading, Reset, width);
            bool side = width >= D(535);
            int monitor = Math.Min(D(286), side ? Math.Max(D(192), width / 3) : width);
            int col = side ? monitor + D(24) : 0;
            int content = width - col;
            int sampleHeight = monitor * 56 / 100 + Head + D(5);
            int fieldsHeight = Measure(hint, content) + D(12) + Measure(defaults, content);
            foreach (var row in rows) fieldsHeight += row.RowHeight(content);
            int y = sensitivityHeading.Bottom + Gap;
            int left = side ? Pad : Pad + (width - monitor) / 2;
            int block = side ? Math.Max(sampleHeight, fieldsHeight) : sampleHeight;
            Preview.SetBounds(left, y + (block - sampleHeight) / 2, monitor, monitor * 56 / 100);
            int action = play.PreferredWidth, note = Math.Min(monitor - action - Gap, TextRenderer.MeasureText("Moving to edge", Font).Width + D(3));
            play.SetBounds(left + (monitor - action - note - Gap) / 2, Preview.Bottom + D(5), action, Head);
            caption.SetBounds(play.Right + Gap, play.Top, note, Head);
            int fieldY = y + (side ? (block - fieldsHeight) / 2 : block + Gap), x = Pad + col;
            int next = Place(hint, x, fieldY, content) + D(6);
            foreach (var row in rows) {
                row.SetBounds(x, next, content, row.RowHeight(content));
                next = row.Bottom;
            }
            Place(defaults, x, next + D(6), content);
            return Math.Max(y + block, defaults.Bottom) + Pad;
        }
        int LayoutAbout(int width)
        {
            int button = TextWidth(CheckUpdates) + D(48);
            int headingWidth = TextWidth(title) + D(24);
            bool stack = width - button < Math.Max(headingWidth + TextWidth(version), D(260)) + Gap;
            int text = stack ? width : width - button - Gap;
            title.SetBounds(Pad, Gap, headingWidth, Font.Height + D(4));
            version.SetBounds(title.Right, title.Top, Math.Max(1, text - headingWidth), title.Height);
            int y = Place(updates, Pad, title.Bottom + D(2), text);
            int buttonHeight = Math.Max(D(35), Font.Height + Gap);
            CheckUpdates.SetBounds(stack ? Pad : Pad + width - button, stack ? y + D(6) : (Gap + y - buttonHeight) / 2,
                button, buttonHeight);
            aboutDivider.SetBounds(Pad, Math.Max(y, CheckUpdates.Bottom) + D(10), width, D(1));
            int x = Pad;
            y = aboutDivider.Bottom + D(5);
            foreach (var link in new[] { Windows, GitHub, Diagnostics }) {
                int w = link.PreferredWidth;
                if (x != Pad && x + w > Pad + width) { x = Pad; y += Head + D(3); }
                link.SetBounds(x, y, w, Head);
                x = link.Right + D(24);
            }
            y += Head;
            bool hasMessage = Error.Text.Length != 0 && Error.Text != "Ready";
            Error.Visible = hasMessage;
            if (hasMessage) y = Place(Error, Pad, y + D(6), width);
            return y + D(8);
        }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            dpi = Math.Max(1, (int)Math.Round(dpi * factor.Width));
            base.ScaleControl(factor, specified);
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (!ready || layingOut || Width < D(270)) return;
            layingOut = true;
            try {
                int width = ClientSize.Width - Pad * 2;
                bool split = width >= D(632);
                int column = split ? (width - Gap) / 2 : width;
                int a = LayoutStartup(column - 2 * Pad);
                int b = LayoutPermissions(column - 2 * Pad);
                startup.SetBounds(Pad, Gap, column, split ? Math.Max(a, b) : a);
                permissions.SetBounds(split ? startup.Right + Gap : Pad, split ? Gap : startup.Bottom + Gap,
                    column, split ? Math.Max(a, b) : b);
                int y = Math.Max(startup.Bottom, permissions.Bottom) + Gap;
                sensitivity.SetBounds(Pad, y, width, LayoutSensitivity(width - 2 * Pad));
                about.SetBounds(Pad, sensitivity.Bottom + Gap, width, LayoutAbout(width - 2 * Pad));
                Height = about.Bottom + Gap;
            } finally { layingOut = false; }
        }
    }

    // Retain native button keyboard and accessibility behavior for inline actions.
    internal sealed class SettingsLink : Button
    {
        internal string Glyph;
        readonly bool trailing, accent;
        bool hovered;
        internal SettingsLink(string label, string glyph, bool trailing = false, bool accent = true)
        {
            Text = label;
            Glyph = glyph;
            this.trailing = trailing; this.accent = accent;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        int IconWidth { get { return Math.Max(Font.Height + 3, (22 * DeviceDpi + 48) / 96); } }
        internal int PreferredWidth { get { return TextRenderer.MeasureText(Text, Font).Width + IconWidth + 4; } }
        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            bool hot = Enabled && hovered, contrast = SystemInformation.HighContrast;
            Color surface = hot ? Ui.Hover : Ui.Card;
            Color ink = !Enabled ? Ui.Muted : contrast ? (hot ? SystemColors.HighlightText : SystemColors.HotTrack) : accent ? Ui.Accent : Ui.Text;
            e.Graphics.Clear(surface);
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            using (var font = new Font("Segoe MDL2 Assets", 10))
                TextRenderer.DrawText(e.Graphics, Glyph, font, new Rectangle(trailing ? Width - IconWidth : 0, 0, IconWidth, Height),
                    accent || contrast ? ink : Ui.Muted, flags | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(trailing ? 3 : IconWidth + 2, 0, Math.Max(1, Width - IconWidth - 3), Height), ink, flags);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle, ink, surface);
        }
    }
}
